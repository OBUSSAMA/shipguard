using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Identity;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Shipments;

[ApiController, Authorize, Route("api")]
public class ShipmentsController(ShipmentService service, WebhookService webhooks, ShipGuardDb db, ICurrentUser me, AuditService audit) : ControllerBase
{
    [HttpPost("shipments"), Authorize(Policy = Policies.Book)]
    public async Task<ActionResult<ShipmentView>> Create(CreateShipmentRequest r, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey)
    {
        var res = await service.CreateAsync(r, idempotencyKey);
        Response.Headers["Idempotent-Replay"] = res.Replayed.ToString().ToLowerInvariant();
        return StatusCode(res.Replayed ? 200 : 201, res.Shipment);
    }

    [HttpGet("shipments")]
    public Task<PagedResult<ShipmentView>> List(int page = 0, int size = 12, ShipmentStatus? status = null, RiskBand? band = null, string? q = null)
        => service.SearchAsync(page, size, status, band, q);

    [HttpGet("shipments/{id:guid}")]
    public Task<ShipmentView> Get(Guid id) => service.GetAsync(id);

    [HttpPost("shipments/{id:guid}/cancel"), Authorize(Policy = Policies.Book)]
    public Task<ShipmentView> Cancel(Guid id) => service.CancelAsync(id);

    /// <summary>SANDBOX helper: acts as the carrier. Sends a really signed tracking event through the webhook handler
    /// (signature check + de-duplication). duplicate=true sends the SAME event twice.</summary>
    [HttpPost("shipments/{id:guid}/simulate-tracking"), Authorize(Policy = Policies.Book)]
    public async Task<SimulationResult> Simulate(Guid id, string type = "picked_up", bool duplicate = false)
    {
        var s = await service.Owned(id);
        if (s.Environment != EnvironmentType.SANDBOX) throw AppException.Forbidden("Only available in SANDBOX");
        if (s.TrackingNumber is null) throw AppException.Conflict("The shipment has no tracking number yet");
        if (!ShipmentService.TrackingTypes.Contains(type)) throw AppException.BadRequest($"Unknown event type. Use one of: {string.Join(", ", ShipmentService.TrackingTypes)}");
        var carrier = await db.Carriers.FirstAsync(c => c.Id == s.CarrierId);
        var payload = JsonSerializer.Serialize(new { id = "evt_sim_" + Guid.NewGuid(), type, trackingNumber = s.TrackingNumber, location = s.DestinationCity });
        var sig = webhooks.Sign(carrier, payload);
        var first = await webhooks.HandleAsync(carrier.Id, payload, sig);
        var second = duplicate ? await webhooks.HandleAsync(carrier.Id, payload, sig) : null;
        return new SimulationResult(first, second);
    }

    // ---------- reference data ----------
    [HttpGet("carriers")]
    public async Task<List<CarrierView>> Carriers() =>
        await db.Carriers.Where(c => c.TenantId == me.TenantId).OrderBy(c => c.Name)
            .Select(c => new CarrierView(c.Id, c.Name, c.Code, c.ReliabilityScore, c.RatePerKm, c.Active)).ToListAsync();

    [HttpGet("carriers/{id:guid}/webhook-secret"), Authorize(Policy = Policies.Admin)]
    public async Task<object> Secret(Guid id)
    {
        var c = await db.Carriers.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == me.TenantId) ?? throw AppException.NotFound("Carrier not found");
        await audit.LogAsync("CARRIER_SECRET_VIEWED", "CARRIER", c.Id, c.Name);
        return new { carrierId = c.Id, secret = c.WebhookSecret };
    }

    [HttpGet("meta/cities")]
    public List<CityView> Cities() => Geo.Cities.Select(c => new CityView(c.Name, c.Country)).ToList();
}

/// <summary>Public endpoint called by carriers. Protected by the HMAC signature, not by a login.</summary>
[ApiController, Route("api/webhooks")]
public class WebhooksController(WebhookService webhooks) : ControllerBase
{
    [HttpPost("carrier/{carrierId:guid}"), AllowAnonymous]
    public async Task<object> Carrier(Guid carrierId, [FromHeader(Name = "X-ShipGuard-Signature")] string? signature)
    {
        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync();
        return new { status = await webhooks.HandleAsync(carrierId, payload, signature) };
    }
}
