// Shapes of the API responses (they mirror the C# records).
export type Role = 'SHIPPER_ADMIN' | 'SHIPPER_OPERATOR' | 'RISK_REVIEWER' | 'SUPPORT' | 'PLATFORM_ADMIN';
export type Environment = 'SANDBOX' | 'PRODUCTION';
export type ShipmentStatus = 'CREATED' | 'BOOKED' | 'PICKED_UP' | 'IN_TRANSIT' | 'DELIVERED' | 'DELAYED' | 'HELD' | 'CANCELLED' | 'RETURNED';
export type RiskBand = 'AUTO_ROUTE' | 'REVIEW' | 'HOLD';
export type ReviewStatus = 'NOT_REQUIRED' | 'PENDING' | 'APPROVED' | 'HELD';
export type ReconStatus = 'MATCHED' | 'UNMATCHED' | 'DISCREPANCY';
export type ServiceLevel = 'ECONOMY' | 'STANDARD' | 'EXPRESS';

export interface Paged<T> { items: T[]; page: number; size: number; total: number; totalPages: number; }

export interface UserProfile { id: string; email: string; fullName: string; role: Role; tenantId: string; tenantShortId: string; tenantName: string; environment: Environment; lastLoginAt: string | null; }
export interface AuthResponse { accessToken: string; refreshToken: string; expiresInSeconds: number; user: UserProfile; }
export interface Tenant { id: string; shortId: string; name: string; environment: Environment; webhookUrl: string | null; createdAt: string; userCount: number; }
export interface TeamMember { id: string; email: string; fullName: string; role: Role; active: boolean; createdAt: string; lastLoginAt: string | null; }
export interface ApiKey { id: string; name: string; prefix: string; revoked: boolean; createdAt: string; }
export interface Audit { id: string; action: string; actorEmail: string | null; actorRole: string | null; entityType: string | null; entityId: string | null; details: string | null; ip: string | null; correlationId: string | null; createdAt: string; }

export interface Carrier { id: string; name: string; code: string; reliabilityScore: number; ratePerKm: number; active: boolean; }
export interface City { name: string; country: string; }
export interface ShipEvent { type: string; message: string | null; location: string | null; actor: string | null; createdAt: string; }
export interface Shipment {
  id: string; reference: string; tenantId: string; tenantName: string; tenantShortId: string; carrierId: string; carrierName: string; trackingNumber: string | null;
  originCity: string; destinationCity: string; distanceKm: number; weightKg: number; lengthCm: number; widthCm: number; heightCm: number;
  declaredValue: number; currency: string; serviceLevel: ServiceLevel; status: ShipmentStatus; quotedPrice: number;
  riskScore: number | null; riskBand: RiskBand | null; riskAssessmentId: string | null; holdReason: string | null;
  createdByName: string | null; reviewedByName: string | null; idempotencyKey: string | null; correlationId: string | null; environment: Environment;
  expectedDelivery: string; createdAt: string; updatedAt: string; events: ShipEvent[] | null;
}

export interface Factor { name: string; impact: number; detail: string; }
export interface Assessment {
  id: string; shipmentId: string; shipmentReference: string; route: string; weightKg: number; declaredValue: number; currency: string; carrierName: string;
  shipmentStatus: string; score: number; band: RiskBand; modelVersion: string; factors: Factor[]; features: Record<string, any>; cacheHit: boolean;
  reviewStatus: ReviewStatus; reviewedByName: string | null; reviewedAt: string | null; reviewNote: string | null; createdAt: string;
  timeline: ShipEvent[] | null; reviewHistory: Audit[] | null;
}
export interface ScoreResponse { score: number; band: RiskBand; modelVersion: string; factors: Factor[]; cacheHit: boolean; }
export interface ModelInfo { version: string; algorithm: string; trainedAt: string; trainingNote: string; weights: Record<string, number>; bands: string[]; }

export interface Invoice { id: string; number: string; carrierName: string; invoiceDate: string; currency: string; totalAmount: number; lineCount: number; }
export interface ReconRecord { id: string; shipmentId: string; shipmentReference: string; route: string; carrierName: string; currency: string; invoiceId: string | null; invoiceNumber: string | null; status: ReconStatus; expectedAmount: number; billedAmount: number | null; difference: number; note: string | null; createdAt: string; }
export interface ReconCounts { matched: number; unmatched: number; discrepancy: number; }

export interface Notice { id: string; type: string; title: string; message: string | null; severity: 'INFO' | 'WARNING' | 'CRITICAL'; read: boolean; emailStatus: string | null; link: string | null; createdAt: string; }

export interface Dashboard {
  totalShipments: number; activeShipments: number; autoRoutedRate: number; reviewRate: number; heldRate: number; pendingReviews: number;
  matched: number; unmatched: number; discrepancies: number;
  shipmentsOverTime: { date: string; created: number; delayed: number }[];
  decisions: { name: string; count: number }[]; riskBands: { name: string; count: number }[]; statuses: { name: string; count: number }[];
  recentActivity: Audit[];
}
