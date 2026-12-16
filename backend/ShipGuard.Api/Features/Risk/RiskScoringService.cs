using System.Text.Json;
using Prometheus;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Shipments;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Risk;

/// <summary>
/// Scores shipments. Redis caches results for a short time (key = model version + hash of the normalized, non-personal features).
/// If Redis is down the model is called directly: booking never depends on the cache.
/// </summary>
public class RiskScoringService(RiskModel model, RedisGuard redis, ShipGuardDb db)
{
    private static readonly Counter CacheCounter = Metrics.CreateCounter("shipguard_risk_cache_total", "Risk score cache lookups", "result");
    private static readonly Counter Decisions = Metrics.CreateCounter("shipguard_risk_decisions_total", "Risk decisions", "band");
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    public RiskModel Model => model;

    public async Task<(ModelResult Result, bool CacheHit)> ScoreAsync(RiskFeatures raw)
    {
        var f = raw.Normalize();
        var key = $"risk:score:{model.Version}:{Hashing.Sha256Hex(f.Canonical())}";

        var cached = await redis.GetAsync(key);
        if (cached is not null)
        {
            try
            {
                var hit = JsonSerializer.Deserialize<ModelResult>(cached);
                if (hit is not null) { CacheCounter.WithLabels("hit").Inc(); return (hit, true); }
            }
            catch (JsonException) { /* corrupt entry: ignore and recompute */ }
        }
        CacheCounter.WithLabels("miss").Inc();

        var result = model.Score(f);
        await redis.SetAsync(key, JsonSerializer.Serialize(result), Ttl); // best effort
        return (result, false);
    }

    /// <summary>Scores a shipment and adds the assessment to the DB context (the caller saves).</summary>
    public async Task<RiskAssessment> AssessAsync(Shipment s, Carrier carrier, DateTime at)
    {
        var features = new RiskFeatures(s.DistanceKm, s.WeightKg, carrier.ReliabilityScore, at.Hour, (double)s.DeclaredValue, Geo.WeatherRisk(s.DestinationCity, at));
        var (res, hit) = await ScoreAsync(features);
        var band = RiskModel.BandFor(res.Score);
        var n = features.Normalize();
        var a = new RiskAssessment
        {
            TenantId = s.TenantId, ShipmentId = s.Id, Score = res.Score, Band = band, ModelVersion = model.Version, CacheHit = hit,
            FactorsJson = JsonSerializer.Serialize(res.Factors),
            FeaturesJson = JsonSerializer.Serialize(new { distanceKm = n.DistanceKm, weightKg = n.WeightKg, carrierReliability = n.CarrierReliability, hourUtc = n.HourUtc, declaredValue = n.DeclaredValue, weatherRisk = n.WeatherRisk }),
            ReviewStatus = band == RiskBand.REVIEW ? ReviewStatus.PENDING : ReviewStatus.NOT_REQUIRED,
            CreatedAt = at,
        };
        db.RiskAssessments.Add(a);
        s.RiskScore = res.Score; s.RiskBand = band; s.RiskAssessmentId = a.Id;
        Decisions.WithLabels(band.ToString()).Inc();
        return a;
    }
}
