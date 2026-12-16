using System.Text.Json;
using ShipGuard.Api.Domain;

namespace ShipGuard.Api.Features.Risk;

/// <summary>The inputs of the model. All non-personal: no names, no addresses, only city-level distance.</summary>
public record RiskFeatures(double DistanceKm, double WeightKg, double CarrierReliability, int HourUtc, double DeclaredValue, bool WeatherRisk)
{
    public bool OffHours => HourUtc < 6 || HourUtc >= 22;

    /// <summary>Rounds the inputs. The model always scores the ROUNDED values, so the cache key (built from them) is exact.</summary>
    public RiskFeatures Normalize() => new(Math.Round(DistanceKm / 10) * 10, Math.Round(WeightKg, 1), Math.Round(CarrierReliability, 2),
        HourUtc, Math.Round(DeclaredValue / 50) * 50, WeatherRisk);

    public string Canonical() => $"{DistanceKm}|{WeightKg}|{CarrierReliability}|{(OffHours ? 1 : 0)}|{DeclaredValue}|{(WeatherRisk ? 1 : 0)}";
}

public record Factor(string Name, double Impact, string Detail);
public record ModelResult(double Score, List<Factor> Factors);

/// <summary>
/// Logistic-regression delay/risk model. Weights come from risk-model-v1.json (hand-calibrated on SYNTHETIC rules;
/// scripts/train_risk_model.py shows the offline training approach). Replacing it with an ONNX model
/// (Microsoft.ML.OnnxRuntime) only means changing this class.
/// </summary>
public class RiskModel
{
    public string Version { get; }
    public string Algorithm { get; }
    public string TrainedAt { get; }
    public string TrainingNote { get; }
    public Dictionary<string, double> Weights { get; }
    private readonly double _bias;

    public RiskModel()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "risk-model-v1.json")));
        var r = doc.RootElement;
        Version = r.GetProperty("version").GetString()!;
        Algorithm = r.GetProperty("algorithm").GetString()!;
        TrainedAt = r.GetProperty("trainedAt").GetString()!;
        TrainingNote = r.GetProperty("trainingNote").GetString()!;
        _bias = r.GetProperty("bias").GetDouble();
        Weights = r.GetProperty("weights").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble());
    }

    public static RiskBand BandFor(double score) => score < 0.30 ? RiskBand.AUTO_ROUTE : score < 0.70 ? RiskBand.REVIEW : RiskBand.HOLD;

    public ModelResult Score(RiskFeatures f)
    {
        var parts = new (string key, string name, double x, string detail)[]
        {
            ("distance", "Long distance", Math.Log(1 + f.DistanceKm / 100), $"{f.DistanceKm:N0} km route"),
            ("weight", "Heavy shipment", Math.Log(1 + f.WeightKg / 10), $"{f.WeightKg:N1} kg"),
            ("value", "High declared value", Math.Log(1 + f.DeclaredValue / 1000), $"{f.DeclaredValue:N0} declared"),
            ("carrierRisk", "Carrier reliability", 1 - f.CarrierReliability, $"reliability {f.CarrierReliability:P0}"),
            ("offHours", "Off-hours booking", f.OffHours ? 1 : 0, $"booked at {f.HourUtc:00}:00 UTC"),
            ("weather", "Weather / route risk", f.WeatherRisk ? 1 : 0, "adverse conditions on the lane (synthetic)"),
        };
        var z = _bias;
        var factors = new List<Factor>();
        foreach (var p in parts)
        {
            var c = Weights.GetValueOrDefault(p.key) * p.x;
            z += c;
            if (c >= 0.25) factors.Add(new Factor(p.name, Math.Round(c, 2), p.detail));
        }
        var score = Math.Round(1.0 / (1.0 + Math.Exp(-z)), 4);
        factors = factors.OrderByDescending(x => x.Impact).Take(3).ToList();
        if (factors.Count == 0) factors.Add(new Factor("No significant risk factors", 0, "All inputs are within the normal range"));
        return new ModelResult(score, factors);
    }
}
