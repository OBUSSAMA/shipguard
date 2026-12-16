using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Identity;
using ShipGuard.Api.Features.Notifications;
using ShipGuard.Api.Features.Reconciliation;
using ShipGuard.Api.Features.Risk;
using ShipGuard.Api.Features.Shipments;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Demo;

/// <summary>Creates realistic SYNTHETIC shipments (last 14 days) so a fresh account is not empty. They go through the real risk model.</summary>
public class DemoDataService(ShipGuardDb db, RiskScoringService risk, ShipmentService shipments, ReconciliationService reconciliation)
{
    public async Task<int> SeedAsync(Guid tenantId, string createdBy, int count)
    {
        var org = await db.Orgs.FirstAsync(o => o.Id == tenantId);
        var carriers = await db.Carriers.Where(c => c.TenantId == tenantId).ToListAsync();
        var rnd = new Random();
        var now = DateTime.UtcNow;
        var cities = Geo.Cities;

        for (var i = 0; i < count; i++)
        {
            var o = cities[rnd.Next(cities.Length)];
            City d; do { d = cities[rnd.Next(cities.Length)]; } while (d.Name == o.Name);
            var carrier = carriers[rnd.Next(carriers.Count)];
            var r = rnd.NextDouble();
            double weight, value;
            if (r < 0.74) { weight = 1 + rnd.NextDouble() * 60; value = 50 + rnd.NextDouble() * 1500; }
            else if (r < 0.90) { weight = 80 + rnd.NextDouble() * 400; value = 3000 + rnd.NextDouble() * 20000; }
            else { weight = 400 + rnd.NextDouble() * 1500; value = 25000 + rnd.NextDouble() * 150000; }

            var created = now.AddDays(-rnd.Next(14)).Date.AddHours(6 + rnd.Next(15)).AddMinutes(rnd.Next(60));
            if (created > now) created = now.AddMinutes(-(5 + rnd.Next(50)));
            var level = (ServiceLevel)rnd.Next(3);
            var dist = Geo.DistanceKm(o, d);

            var s = new Shipment
            {
                TenantId = tenantId, CarrierId = carrier.Id, Reference = ShipmentService.NewReference(), OriginCity = o.Name, DestinationCity = d.Name,
                DistanceKm = dist, WeightKg = Math.Round(weight, 1), LengthCm = 30 + rnd.Next(70), WidthCm = 20 + rnd.Next(50), HeightCm = 15 + rnd.Next(40),
                DeclaredValue = Math.Round((decimal)value, 2), Currency = "EUR", ServiceLevel = level, QuotedPrice = ShipmentService.Quote(dist, weight, level, carrier),
                ExpectedDelivery = ShipmentService.ExpectedDelivery(created, dist, level), CreatedById = null, CreatedByName = createdBy,
                IdempotencyKey = "seed-" + Guid.NewGuid(), CorrelationId = Guid.NewGuid().ToString(), Environment = org.Environment, CreatedAt = created, UpdatedAt = created,
            };
            db.Shipments.Add(s);
            shipments.AddEvent(s, "CREATED", $"Shipment request received: {o.Name} -> {d.Name}", null, createdBy, created);

            var a = await risk.AssessAsync(s, carrier, created);
            shipments.AddEvent(s, "RISK_SCORED", $"Risk score {a.Score:0.00} -> {a.Band} (model {a.ModelVersion})", null, "risk-engine", created.AddSeconds(1));
            var t = created.AddSeconds(2);
            var outcome = rnd.NextDouble();

            void Book(DateTime at) { s.TrackingNumber = "SG" + rnd.NextInt64(100_000_000, 999_999_999); s.Status = ShipmentStatus.BOOKED; shipments.AddEvent(s, "BOOKED", $"Booked with the carrier, tracking {s.TrackingNumber}", null, "risk-engine", at); }
            void Travel(DateTime at)
            {
                // follow the carrier's tracking events as far as "time has passed"
                var hoursSince = (now - at).TotalHours;
                if (hoursSince < 2 || outcome < 0.10) return;                                     // just booked
                s.Status = ShipmentStatus.PICKED_UP; shipments.AddEvent(s, "PICKED_UP", "Carrier reported: picked up", o.Name, carrier.Name, at.AddHours(2));
                if (hoursSince < 14 || outcome < 0.22) return;
                s.Status = ShipmentStatus.IN_TRANSIT; shipments.AddEvent(s, "IN_TRANSIT", "Carrier reported: in transit", null, carrier.Name, at.AddHours(12));
                if (rnd.NextDouble() < (1 - carrier.ReliabilityScore) * 2.2)
                { s.Status = ShipmentStatus.DELAYED; shipments.AddEvent(s, "DELAYED", "Carrier reported: delayed", d.Name, carrier.Name, at.AddHours(20)); if (rnd.NextDouble() < 0.6) return; }
                if (hoursSince < 36) return;
                if (outcome > 0.97) { s.Status = ShipmentStatus.RETURNED; shipments.AddEvent(s, "RETURNED", "Carrier reported: returned", o.Name, carrier.Name, at.AddHours(30)); return; }
                s.Status = ShipmentStatus.DELIVERED; shipments.AddEvent(s, "DELIVERED", "Carrier reported: delivered", d.Name, carrier.Name, at.AddHours(34));
            }

            switch (a.Band)
            {
                case RiskBand.AUTO_ROUTE: Book(t); Travel(t); break;
                case RiskBand.REVIEW:
                    shipments.AddEvent(s, "REVIEW_REQUIRED", "Sent to the risk review queue", null, "risk-engine", t);
                    if (outcome < 0.35) // already decided by a reviewer
                    {
                        var ok = outcome < 0.22;
                        a.ReviewStatus = ok ? ReviewStatus.APPROVED : ReviewStatus.HELD; a.ReviewedByName = "Rania Risk-Reviewer"; a.ReviewedAt = created.AddHours(3);
                        a.ReviewNote = ok ? "Known shipper lane, value consistent with history" : "Declared value does not match the goods description";
                        s.ReviewedByName = a.ReviewedByName;
                        shipments.AddEvent(s, ok ? "REVIEW_APPROVED" : "REVIEW_HELD", (ok ? "Approved" : "Held") + " by Rania Risk-Reviewer", null, "Rania Risk-Reviewer", created.AddHours(3));
                        if (ok) { Book(created.AddHours(3)); Travel(created.AddHours(3)); }
                        else { s.Status = ShipmentStatus.HELD; s.HoldReason = "Held by risk reviewer Rania Risk-Reviewer"; }
                    }
                    break;
                default:
                    s.Status = ShipmentStatus.HELD; s.HoldReason = $"Held by the risk engine (score {a.Score:0.00})";
                    shipments.AddEvent(s, "HELD", s.HoldReason, null, "risk-engine", t);
                    break;
            }
            var last = db.ChangeTracker.Entries<ShipmentEvent>().Where(e => e.Entity.ShipmentId == s.Id).Max(e => e.Entity.CreatedAt);
            s.UpdatedAt = last > now ? now : last;
        }
        await db.SaveChangesAsync();
        await reconciliation.RunAsync(tenantId, false);
        return count;
    }
}

public class DemoSeeder(IServiceScopeFactory scopes, IConfiguration config, ILogger<DemoSeeder> log) : IHostedService
{
    public const string DemoPassword = "Demo@1234";

    public async Task StartAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShipGuardDb>();
        // Demo: creates the tables from the model (EF migrations are the production path). Retries while PostgreSQL starts.
        for (var attempt = 1; ; attempt++)
        {
            try { await db.Database.EnsureCreatedAsync(ct); break; }
            catch (Exception e) when (attempt < 15) { log.LogWarning("Database not ready yet ({Attempt}/15): {Message}", attempt, e.Message); await Task.Delay(2000, ct); }
        }
        if (!config.GetValue("Demo:Seed", true) || await db.Orgs.AnyAsync(ct)) return;

        var org = new ShipperOrg { Name = "Northwind Logistics" };
        db.Orgs.Add(org);
        AppUser U(string name, string email, Role role) => new() { TenantId = org.Id, FullName = name, Email = email, Role = role, PasswordHash = BCrypt.Net.BCrypt.HashPassword(DemoPassword) };
        var admin = U("Sofia Shipper-Admin", "admin@shipguard.demo", Role.SHIPPER_ADMIN);
        var operatorUser = U("Omar Operator", "operator@shipguard.demo", Role.SHIPPER_OPERATOR);
        var reviewer = U("Rania Risk-Reviewer", "reviewer@shipguard.demo", Role.RISK_REVIEWER);
        db.Users.AddRange(admin, operatorUser, reviewer, U("Sam Support", "support@shipguard.demo", Role.SUPPORT), U("Paula Platform-Admin", "platform@shipguard.demo", Role.PLATFORM_ADMIN));
        db.Carriers.AddRange(AuthService.DefaultCarriers(org.Id));
        await db.SaveChangesAsync(ct);

        await scope.ServiceProvider.GetRequiredService<DemoDataService>().SeedAsync(org.Id, admin.FullName, 70);

        db.Notifications.AddRange(
            NotificationService.Make(org.Id, reviewer.Id, "RISK_REVIEW_REQUIRED", "Shipments waiting in the risk review queue", "Open the risk review queue to approve or hold them.", Severity.WARNING, "/risk"),
            NotificationService.Make(org.Id, admin.Id, "RECONCILIATION_DISCREPANCY", "Reconciliation discrepancies found", "Some carrier invoices differ from the quoted price.", Severity.WARNING, "/reconciliation"),
            NotificationService.Make(org.Id, admin.Id, "WELCOME", "Welcome to ShipGuard", "This is a SANDBOX organization filled with synthetic demo data.", Severity.INFO, "/dashboard"),
            NotificationService.Make(org.Id, operatorUser.Id, "WELCOME", "Welcome to ShipGuard", "Book a shipment and watch the risk score decide how it is routed.", Severity.INFO, "/shipments"));
        await db.SaveChangesAsync(ct);
        log.LogInformation("Demo data created. Sign in with admin@shipguard.demo / {Password}", DemoPassword);
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

[ApiController, Authorize, Route("api/demo")]
public class DemoController(DemoDataService data, ICurrentUser me) : ControllerBase
{
    /// <summary>Adds synthetic shipments to the current (SANDBOX) organization so an empty account can be explored.</summary>
    [HttpPost("seed"), Authorize(Policy = Policies.Admin)]
    public async Task<object> Seed() => new { created = await data.SeedAsync(me.TenantId, me.Name, 40) };
}
