using System.ComponentModel.DataAnnotations;
using ShipGuard.Api.Domain;

namespace ShipGuard.Api.Features.Shipments;

public record CreateShipmentRequest(
    [Required] string OriginCity,
    [Required] string DestinationCity,
    [Range(0.1, 5000, ErrorMessage = "Weight must be between 0.1 and 5000 kg")] double WeightKg,
    [Range(1, 300)] double LengthCm,
    [Range(1, 300)] double WidthCm,
    [Range(1, 300)] double HeightCm,
    [Range(typeof(decimal), "1", "1000000", ErrorMessage = "Declared value must be between 1 and 1,000,000")] decimal DeclaredValue,
    [Required, RegularExpression("EUR|USD|MAD|GBP", ErrorMessage = "Supported currencies: EUR, USD, MAD, GBP")] string Currency,
    ServiceLevel ServiceLevel,
    Guid? CarrierId);

public record EventView(string Type, string? Message, string? Location, string? Actor, DateTime CreatedAt);

public record ShipmentView(
    Guid Id, string Reference, Guid TenantId, string TenantName, string TenantShortId, Guid CarrierId, string CarrierName,
    string? TrackingNumber, string OriginCity, string DestinationCity, double DistanceKm, double WeightKg,
    double LengthCm, double WidthCm, double HeightCm, decimal DeclaredValue, string Currency, ServiceLevel ServiceLevel,
    ShipmentStatus Status, decimal QuotedPrice, double? RiskScore, RiskBand? RiskBand, Guid? RiskAssessmentId, string? HoldReason,
    string? CreatedByName, string? ReviewedByName, string? IdempotencyKey, string? CorrelationId, EnvironmentType Environment,
    DateTime ExpectedDelivery, DateTime CreatedAt, DateTime UpdatedAt, List<EventView>? Events);

public record CreateResult(ShipmentView Shipment, bool Replayed);
public record SimulationResult(string First, string? Second);
public record CarrierView(Guid Id, string Name, string Code, double ReliabilityScore, decimal RatePerKm, bool Active);
public record CityView(string Name, string Country);
