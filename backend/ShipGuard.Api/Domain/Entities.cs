namespace ShipGuard.Api.Domain;

// Enum names are upper-case on purpose: they are sent to the UI exactly like this (JSON strings).
public enum Role { SHIPPER_ADMIN, SHIPPER_OPERATOR, RISK_REVIEWER, SUPPORT, PLATFORM_ADMIN }
public enum EnvironmentType { SANDBOX, PRODUCTION }
public enum ShipmentStatus { CREATED, BOOKED, PICKED_UP, IN_TRANSIT, DELIVERED, DELAYED, HELD, CANCELLED, RETURNED }
public enum ServiceLevel { ECONOMY, STANDARD, EXPRESS }
/// <summary>Risk bands: 0.00-0.29 AUTO_ROUTE, 0.30-0.69 REVIEW, 0.70-1.00 HOLD.</summary>
public enum RiskBand { AUTO_ROUTE, REVIEW, HOLD }
public enum ReviewStatus { NOT_REQUIRED, PENDING, APPROVED, HELD }
public enum ReconStatus { MATCHED, UNMATCHED, DISCREPANCY }
public enum Severity { INFO, WARNING, CRITICAL }

/// <summary>A shipper organisation = a tenant. Everything belongs to exactly one.</summary>
public class ShipperOrg
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public EnvironmentType Environment { get; set; } = EnvironmentType.SANDBOX;
    public string? WebhookUrl { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string ShortId => "SHP-" + Id.ToString("N")[..8].ToUpperInvariant();
}

public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string FullName { get; set; } = "";
    public Role Role { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public bool Revoked { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Carrier
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    /// <summary>0..1, higher = more reliable. Feeds the risk model.</summary>
    public double ReliabilityScore { get; set; } = 0.9;
    public decimal RatePerKm { get; set; } = 0.5m;
    /// <summary>Shared secret used to verify the HMAC signature of this carrier's webhooks.</summary>
    public string WebhookSecret { get; set; } = "";
    public bool Active { get; set; } = true;
}

public class ApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string KeyHash { get; set; } = "";
    public Guid CreatedBy { get; set; }
    public bool Revoked { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public Guid? ActorId { get; set; }
    public string? ActorEmail { get; set; }
    public string? ActorRole { get; set; }
    public string Action { get; set; } = "";
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? Ip { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Shipment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Reference { get; set; } = "";
    public Guid CarrierId { get; set; }
    public string? TrackingNumber { get; set; }
    public string OriginCity { get; set; } = "";
    public string DestinationCity { get; set; } = "";
    public double DistanceKm { get; set; }
    public double WeightKg { get; set; }
    public double LengthCm { get; set; }
    public double WidthCm { get; set; }
    public double HeightCm { get; set; }
    public decimal DeclaredValue { get; set; }
    public string Currency { get; set; } = "EUR";
    public ServiceLevel ServiceLevel { get; set; } = ServiceLevel.STANDARD;
    public ShipmentStatus Status { get; set; } = ShipmentStatus.CREATED;
    public decimal QuotedPrice { get; set; }
    public double? RiskScore { get; set; }
    public RiskBand? RiskBand { get; set; }
    public Guid? RiskAssessmentId { get; set; }
    public string? HoldReason { get; set; }
    public Guid? CreatedById { get; set; }
    public string? CreatedByName { get; set; }
    public string? ReviewedByName { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? CorrelationId { get; set; }
    public EnvironmentType Environment { get; set; } = EnvironmentType.SANDBOX;
    public DateTime ExpectedDelivery { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One line of the shipment timeline (status changes and carrier tracking events).</summary>
public class ShipmentEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ShipmentId { get; set; }
    public string Type { get; set; } = "";
    public string? Message { get; set; }
    public string? Location { get; set; }
    public string? Actor { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class IdempotencyRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Key { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public Guid ShipmentId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class WebhookEventRecord
{
    public string EventId { get; set; } = "";
    public Guid CarrierId { get; set; }
    public string Type { get; set; } = "";
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}

public class RiskAssessment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ShipmentId { get; set; }
    public double Score { get; set; }
    public RiskBand Band { get; set; }
    public string ModelVersion { get; set; } = "";
    public string FactorsJson { get; set; } = "[]";   // top contributing factors
    public string FeaturesJson { get; set; } = "{}";  // non-personal model inputs
    public bool CacheHit { get; set; }
    public ReviewStatus ReviewStatus { get; set; } = ReviewStatus.NOT_REQUIRED;
    public Guid? ReviewedBy { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Message { get; set; }
    public Severity Severity { get; set; } = Severity.INFO;
    public bool Read { get; set; }
    public string? EmailStatus { get; set; }
    public string? Link { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class CarrierInvoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CarrierId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly InvoiceDate { get; set; }
    public string Currency { get; set; } = "EUR";
    public decimal TotalAmount { get; set; }
    public int LineCount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class InvoiceLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvoiceId { get; set; }
    public Guid ShipmentId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>A delivered shipment compared with what the carrier billed.</summary>
public class ReconciliationRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ShipmentId { get; set; }
    public Guid? InvoiceId { get; set; }
    public ReconStatus Status { get; set; }
    public decimal ExpectedAmount { get; set; }
    public decimal? BilledAmount { get; set; }
    public decimal Difference { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
