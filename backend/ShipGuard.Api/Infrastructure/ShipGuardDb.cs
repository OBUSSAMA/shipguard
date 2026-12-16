using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Domain;

namespace ShipGuard.Api.Infrastructure;

public class ShipGuardDb(DbContextOptions<ShipGuardDb> options) : DbContext(options)
{
    public DbSet<ShipperOrg> Orgs => Set<ShipperOrg>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Carrier> Carriers => Set<Carrier>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<ShipmentEvent> ShipmentEvents => Set<ShipmentEvent>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<WebhookEventRecord> WebhookEvents => Set<WebhookEventRecord>();
    public DbSet<RiskAssessment> RiskAssessments => Set<RiskAssessment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<CarrierInvoice> CarrierInvoices => Set<CarrierInvoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<ReconciliationRecord> Reconciliation => Set<ReconciliationRecord>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<decimal>().HavePrecision(19, 2); // money is never a float
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasIndex(x => x.Email).IsUnique();
        b.Entity<RefreshToken>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<Carrier>().HasIndex(x => x.TenantId);
        b.Entity<AuditLog>().HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.Entity<Shipment>().HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.Entity<Shipment>().HasIndex(x => x.TrackingNumber);
        b.Entity<Shipment>().HasIndex(x => x.Reference).IsUnique();
        b.Entity<ShipmentEvent>().HasIndex(x => new { x.ShipmentId, x.CreatedAt });
        // The UNIQUE index is the real idempotency guarantee (Redis only adds a fast in-flight lock).
        b.Entity<IdempotencyRecord>().HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
        b.Entity<WebhookEventRecord>().HasKey(x => x.EventId);
        b.Entity<RiskAssessment>().HasIndex(x => x.ShipmentId).IsUnique();
        b.Entity<RiskAssessment>().HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.Entity<Notification>().HasIndex(x => new { x.UserId, x.CreatedAt });
        b.Entity<ReconciliationRecord>().HasIndex(x => x.ShipmentId).IsUnique();
        b.Entity<ReconciliationRecord>().HasIndex(x => x.TenantId);
        b.Entity<CarrierInvoice>().HasIndex(x => x.TenantId);
        b.Entity<InvoiceLine>().HasIndex(x => x.InvoiceId);
    }
}
