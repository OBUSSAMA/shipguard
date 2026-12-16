using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Identity;
using ShipGuard.Api.Features.Shipments;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Risk;

public record ScoreRequest(
    [Range(1, 20000)] double DistanceKm, [Range(0.1, 5000)] double WeightKg,
    [Range(0, 1)] double CarrierReliability, [Range(0, 23)] int HourUtc,
    [Range(0, 1000000)] double DeclaredValue, bool WeatherRisk);

public record ScoreResponse(double Score, RiskBand Band, string ModelVersion, List<Factor> Factors, bool CacheHit);
public record ReviewDecisionRequest([Required] string Decision, [StringLength(300)] string? Note);   // APPROVE | HOLD
public record ModelInfo(string Version, string Algorithm, string TrainedAt, string TrainingNote, Dictionary<string, double> Weights, string[] Bands);

public record AssessmentView(
    Guid Id, Guid ShipmentId, string ShipmentReference, string Route, double WeightKg, decimal DeclaredValue, string Currency, string CarrierName,
    string ShipmentStatus, double Score, RiskBand Band, string ModelVersion, List<Factor> Factors, Dictionary<string, JsonElement> Features,
    bool CacheHit, ReviewStatus ReviewStatus, string? ReviewedByName, DateTime? ReviewedAt, string? ReviewNote, DateTime CreatedAt,
    List<EventView>? Timeline, List<AuditView>? ReviewHistory);

/// <summary>The risk review queue: list cases, show details, record the reviewer's decision with identity + audit.</summary>
public class RiskReviewService(ShipGuardDb db, ICurrentUser me, ShipmentService shipments, AuditService audit, IEventPublisher events)
{
    public async Task<PagedResult<AssessmentView>> ListAsync(int page, int size, RiskBand? band, string? reviewStatus, double? minScore, double? maxScore)
    {
        var q = db.RiskAssessments.Where(a => a.TenantId == me.TenantId);
        if (band is { } b) q = q.Where(a => a.Band == b);
        if (minScore is { } min) q = q.Where(a => a.Score >= min);
        if (maxScore is { } max) q = q.Where(a => a.Score <= max);
        if (!string.IsNullOrWhiteSpace(reviewStatus))
        {
            if (reviewStatus == "DECIDED") q = q.Where(a => a.ReviewStatus == ReviewStatus.APPROVED || a.ReviewStatus == ReviewStatus.HELD);
            else if (Enum.TryParse<ReviewStatus>(reviewStatus, out var rs)) q = q.Where(a => a.ReviewStatus == rs);
        }
        var paged = await q.OrderByDescending(a => a.Score).ThenByDescending(a => a.CreatedAt).ToPagedAsync(page, size);
        var ids = paged.Items.Select(a => a.ShipmentId).ToList();
        var ships = await db.Shipments.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var carriers = await db.Carriers.Where(c => c.TenantId == me.TenantId).ToDictionaryAsync(c => c.Id, c => c.Name);
        return new PagedResult<AssessmentView>(paged.Items.Select(a => Map(a, ships.GetValueOrDefault(a.ShipmentId), carriers, null, null)).ToList(),
            paged.Page, paged.Size, paged.Total, paged.TotalPages);
    }

    public async Task<AssessmentView> GetAsync(Guid id)
    {
        var a = await Owned(id);
        var s = await db.Shipments.FirstOrDefaultAsync(x => x.Id == a.ShipmentId);
        var carriers = await db.Carriers.Where(c => c.TenantId == me.TenantId).ToDictionaryAsync(c => c.Id, c => c.Name);
        var timeline = await db.ShipmentEvents.Where(e => e.ShipmentId == a.ShipmentId).OrderBy(e => e.CreatedAt)
            .Select(e => new EventView(e.Type, e.Message, e.Location, e.Actor, e.CreatedAt)).ToListAsync();
        var key = a.Id.ToString();
        var history = await db.AuditLogs.Where(x => x.TenantId == me.TenantId && x.EntityId == key).OrderBy(x => x.CreatedAt)
            .Select(x => new AuditView(x.Id, x.Action, x.ActorEmail, x.ActorRole, x.EntityType, x.EntityId, x.Details, x.Ip, x.CorrelationId, x.CreatedAt)).ToListAsync();
        return Map(a, s, carriers, timeline, history);
    }

    public async Task<AssessmentView> DecideAsync(Guid id, string decision, string? note)
    {
        var approve = decision.Equals("APPROVE", StringComparison.OrdinalIgnoreCase);
        if (!approve && !decision.Equals("HOLD", StringComparison.OrdinalIgnoreCase)) throw AppException.BadRequest("Decision must be APPROVE or HOLD");
        var a = await Owned(id);
        if (a.ReviewStatus != ReviewStatus.PENDING) throw AppException.Conflict("This case was already reviewed");
        var s = await shipments.Owned(a.ShipmentId);
        if (s.Status != ShipmentStatus.CREATED) throw AppException.Conflict("The shipment is no longer waiting for review");

        a.ReviewStatus = approve ? ReviewStatus.APPROVED : ReviewStatus.HELD;
        a.ReviewedBy = me.UserId; a.ReviewedByName = me.Name; a.ReviewedAt = DateTime.UtcNow; a.ReviewNote = note;
        s.ReviewedByName = me.Name;
        if (approve) shipments.Book(s, me.Name);
        else shipments.Hold(s, $"Held by risk reviewer {me.Name}", me.Name);
        await db.SaveChangesAsync();
        await audit.LogAsync(approve ? "RISK_REVIEW_APPROVED" : "RISK_REVIEW_HELD", "RISK_ASSESSMENT", a.Id,
            $"Shipment {s.Reference} score {a.Score:0.00}" + (string.IsNullOrWhiteSpace(note) ? "" : " - " + note));
        await events.PublishAsync(approve
            ? new DomainEvent("SHIPMENT_BOOKED", s.TenantId, s.Id, s.Reference, $"Approved by {me.Name}, tracking {s.TrackingNumber}")
            : new DomainEvent("SHIPMENT_HELD", s.TenantId, s.Id, s.Reference, $"Held by risk reviewer {me.Name}"));
        return await GetAsync(id);
    }

    private async Task<RiskAssessment> Owned(Guid id) =>
        await db.RiskAssessments.FirstOrDefaultAsync(a => a.Id == id && a.TenantId == me.TenantId) ?? throw AppException.NotFound("Assessment not found");

    private static AssessmentView Map(RiskAssessment a, Shipment? s, Dictionary<Guid, string> carriers, List<EventView>? timeline, List<AuditView>? history)
    {
        var factors = JsonSerializer.Deserialize<List<Factor>>(a.FactorsJson) ?? [];
        var features = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(a.FeaturesJson) ?? [];
        return new AssessmentView(a.Id, a.ShipmentId, s?.Reference ?? "-", s is null ? "-" : $"{s.OriginCity} → {s.DestinationCity}", s?.WeightKg ?? 0,
            s?.DeclaredValue ?? 0, s?.Currency ?? "EUR", s is null ? "-" : carriers.GetValueOrDefault(s.CarrierId, "-"), s?.Status.ToString() ?? "-",
            a.Score, a.Band, a.ModelVersion, factors, features, a.CacheHit, a.ReviewStatus, a.ReviewedByName, a.ReviewedAt, a.ReviewNote, a.CreatedAt, timeline, history);
    }
}

[ApiController, Authorize, Route("api/risk")]
public class RiskController(RiskScoringService scoring, RiskReviewService review) : ControllerBase
{
    /// <summary>Stateless "what-if" scoring: nothing is saved.</summary>
    [HttpPost("score")]
    public async Task<ScoreResponse> Score(ScoreRequest r)
    {
        var (res, hit) = await scoring.ScoreAsync(new RiskFeatures(r.DistanceKm, r.WeightKg, r.CarrierReliability, r.HourUtc, r.DeclaredValue, r.WeatherRisk));
        return new ScoreResponse(res.Score, RiskModel.BandFor(res.Score), scoring.Model.Version, res.Factors, hit);
    }

    [HttpGet("model")]
    public ModelInfo Model() => new(scoring.Model.Version, scoring.Model.Algorithm, scoring.Model.TrainedAt, scoring.Model.TrainingNote, scoring.Model.Weights,
        ["0.00-0.29 AUTO_ROUTE", "0.30-0.69 REVIEW", "0.70-1.00 HOLD"]);

    [HttpGet("assessments")]
    public Task<PagedResult<AssessmentView>> List(int page = 0, int size = 15, RiskBand? band = null, string? reviewStatus = null, double? minScore = null, double? maxScore = null)
        => review.ListAsync(page, size, band, reviewStatus, minScore, maxScore);

    [HttpGet("assessments/{id:guid}")]
    public Task<AssessmentView> Get(Guid id) => review.GetAsync(id);

    [HttpGet("review-queue")]
    public Task<PagedResult<AssessmentView>> Queue(int page = 0, int size = 15) => review.ListAsync(page, size, null, "PENDING", null, null);

    [HttpPost("review-queue/{id:guid}/decision"), Authorize(Policy = Policies.Review)]
    public Task<AssessmentView> Decide(Guid id, ReviewDecisionRequest r) => review.DecideAsync(id, r.Decision, r.Note);
}
