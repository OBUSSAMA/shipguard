# ShipGuard · shipments with AI delay & risk prediction

ShipGuard simulates a logistics SaaS: shippers (tenants) book shipments with carriers, every shipment is scored for
delay/risk before it is routed, doubtful ones go to a human review queue, carriers report tracking through signed
webhooks, and finance teams reconcile carrier invoices against the quoted prices. **.NET 8 API + Angular UI.**

> **Honesty note.** This is a **portfolio simulation**, not production software. It is the .NET + Angular counterpart of my
> PayGuard (Spring Boot + React) project: a different domain (logistics instead of payments) on a different stack, written as a
> **single-deployable modular monolith**, not the microservice architecture a real platform would use.
> Carriers, carrier invoices, weather and the risk model are **simulations / synthetic data**.
> See [What is real and what is simulated](#what-is-real-and-what-is-simulated) and [Portfolio notes](#portfolio-notes).

![architecture](docs/architecture.svg)

## Quick start

Needs Docker Desktop. One command:

```
docker compose up --build
```

Open **http://localhost:8080** and click a demo account (password `Demo@1234`):

| Account | Role | Can do |
|---|---|---|
| admin@shipguard.demo | SHIPPER_ADMIN | everything for the tenant: shipments, team, API keys, audit |
| operator@shipguard.demo | SHIPPER_OPERATOR | book / cancel shipments, run reconciliation |
| reviewer@shipguard.demo | RISK_REVIEWER | approve / hold shipments in the review queue |
| support@shipguard.demo | SUPPORT | read-only: shipments, team, audit log |
| platform@shipguard.demo | PLATFORM_ADMIN | admin + `/metrics` |

API docs (Swagger UI): http://localhost:8080/swagger · Health: `/health/live`, `/health/ready`

Kubernetes (Docker Desktop with Kubernetes enabled):

```
docker build -t shipguard:local .
kubectl apply -f k8s/shipguard.yaml
kubectl -n shipguard port-forward svc/shipguard 8080:80
```

### Develop with hot reload

```
docker compose up postgres redis                  # databases only (add "ports: 5432:5432 / 6379:6379" to compose for local access)
cd backend/ShipGuard.Api && dotnet run --urls http://localhost:8080
cd frontend && npm install && npm start           # UI on :4200, proxies /api to :8080
```

## Features

- **Identity**: tenant (shipper organization) registration, login, JWT access token (15 min) + rotating refresh token (hash stored), 5 roles enforced with authorization **policies**, SANDBOX/PRODUCTION per tenant, audit trail, team management, API keys (shown once, hash stored), carriers with a reliability score and a webhook secret.
- **Shipments**: create with `Idempotency-Key`; origin/destination → distance, price quote and ETA; rules-based carrier choice or manual; states `CREATED, BOOKED, PICKED_UP, IN_TRANSIT, DELIVERED, DELAYED, HELD, CANCELLED, RETURNED` with an allowed-transition map; per-shipment timeline.
- **Risk / delay prediction**: synchronous scoring before routing. Bands `0.00-0.29 AUTO_ROUTE` (booked, tracking number issued), `0.30-0.69 REVIEW` (review queue), `0.70-1.00 HOLD` (held + critical alert). Result has score, band, model version and the **top contributing factors**. Signals: distance, weight, carrier reliability, hour of day, declared value, weather/route flag (synthetic). Reviewers approve or hold with a note; their identity and an audit history are stored.
- **Carrier webhooks**: `POST /api/webhooks/carrier/{carrierId}` verifies a `t=…,v1=…` HMAC-SHA256 signature with that carrier's secret (5 min tolerance) and processes each event id once. The sandbox "Send carrier event" button sends a really signed event through this path (and "Send it twice" shows the de-duplication).
- **Redis (cache / coordination only)**: risk-score cache (key = model version + hash of normalized non-personal features, TTL 60 s), per-IP rate limiting (`INCR`+`EXPIRE`), shipment idempotency in-flight lock (`SET NX EX`), webhook de-duplication (`SET NX EX`). Every call goes through `RedisGuard`, which swallows Redis failures: scoring calls the model directly, rate limiting uses an in-memory counter, idempotency and webhooks fall back to PostgreSQL unique constraints. Redis is never the source of truth.
- **Reconciliation**: nightly job (and manual button) compares delivered shipments with simulated carrier invoices → `MATCHED / UNMATCHED / DISCREPANCY`.
- **Notifications**: domain events → in-app notifications per role (toasts + notification center). E-mail is simulated (logged).
- **UI (Angular 18, standalone components, signals)**: branded login, header with tenant name + short id + environment badge + user + role on every page, dashboard with charts, shipments table + detail drawer + create form, risk review queue with gauge and a "try the risk model" panel, assessment detail, reconciliation, notification center, settings (profile, team & roles, API keys, carriers & webhooks), audit log, dark mode, skeleton/empty/error states.
- **Observability**: correlation id on every request/response/log line, Serilog (JSON with `LOG_JSON=true`), Prometheus metrics at `/metrics` (`shipguard_risk_cache_total{result}`, `shipguard_risk_decisions_total{band}`, `shipguard_shipments_created_total{status}`, `shipguard_webhooks_total{result}`, `shipguard_rate_limit_rejected_total`, `shipguard_redis_errors_total`, HTTP metrics), health probes.
- **DevOps**: multi-stage Dockerfile (non-root), docker-compose, Kubernetes manifests, Render blueprint, GitHub Actions CI.

## What is real and what is simulated

| Real | Simulated / not implemented |
|---|---|
| JWT auth, policy-based RBAC, tenant isolation, audit log | Carriers (`SAHARA`, `ATLAS`…) and their invoices: deterministic fake data |
| PostgreSQL via EF Core (Npgsql), unique constraints | Weather/route risk flag: synthetic |
| Idempotency, webhook HMAC + de-duplication | E-mail delivery (logged only) |
| Redis cache/rate limit/locks with fallback | Risk model quality: logistic regression with hand-calibrated weights on **synthetic** rules |
| Risk scoring, review workflow, reconciliation job | **Not implemented:** Kafka + MassTransit outbox, separate microservices, YARP gateway, Polly pipelines, ONNX runtime, OpenTelemetry tracing, Terraform, MFA, EF Core migrations (the demo uses `EnsureCreated`), FluentValidation (DataAnnotations are used), Angular Material/Tailwind/ngx-charts (custom CSS + SVG charts) |

Planned next steps: publish the domain events to Kafka through the MassTransit EF outbox, split the risk engine into its own service behind YARP with a Polly pipeline, load an ONNX model with ONNX Runtime, add OpenTelemetry, replace `EnsureCreated` with migrations.

## Architecture

One ASP.NET Core app organized by feature (`Features/Identity, Shipments, Risk, Notifications, Reconciliation, Dashboard, Demo`) with shared `Domain`, `Infrastructure` and `Common`. One PostgreSQL database (no cross-feature foreign keys), one Redis. Features talk through services and an in-process `IEventPublisher` (`DomainEvent`), which is the seam where Kafka would plug in.

```
Browser (Angular, hash routing) ──> ASP.NET Core 8 (serves the Angular build too)
   CorrelationId → SecurityHeaders → ProblemDetails → RateLimit (Redis) → CORS → JWT → policies
   ├─ Identity   (tenants, users, refresh tokens, carriers, API keys, audit)
   ├─ Shipments  (idempotency, state machine, carrier webhooks, timeline)
   ├─ Risk       (model, Redis score cache, review queue)
   ├─ Notifications (listens to DomainEvent)
   ├─ Reconciliation (nightly BackgroundService)
   └─ PostgreSQL (truth)    Redis (cache + coordination)
```

### Key decisions and trade-offs

1. **Modular monolith instead of microservices**: one deployable and one transaction around "create shipment + score + route". Easy to run and demo; features are separated so they can be split later. Trade-off: no independent scaling.
2. **Risk check is synchronous and fail-closed**: a shipment is never routed before it is scored. Redis being down does **not** fail booking (cache is fail-open).
3. **Idempotency**: `UNIQUE(TenantId, Key)` in PostgreSQL is the guarantee; Redis `SET NX EX` only rejects concurrent duplicates faster. Same key + different body → `422`.
4. **Webhooks**: signature first, then de-duplication by `carrier:event id`, then the state change (only allowed transitions are applied, others are `IGNORED`).
5. **Cache correctness**: the model scores the *normalized* (rounded) features, and the cache key is built from those same values, so a cached score is exactly what the model would return.
6. **Money is `decimal` / `numeric(19,2)`**, never double.
7. **Refresh tokens** are stored hashed and rotated; the access token lives in memory in the SPA and the refresh token in `localStorage` (trade-off: simple, but exposed to XSS; an `HttpOnly` cookie would be stronger).

## Event catalog (in-process today)

| Event | Raised when | Notified roles |
|---|---|---|
| SHIPMENT_BOOKED / SHIPMENT_DELIVERED | auto-route, review approval, carrier event | admin, operator, platform admin |
| SHIPMENT_DELAYED | carrier reports a delay | reviewer, admin, operator |
| RISK_REVIEW_REQUIRED | score in REVIEW band | reviewer, admin |
| SHIPMENT_HELD | score in HOLD band or reviewer holds | reviewer, admin, operator |
| SETTLEMENT_MATCHED / RECONCILIATION_DISCREPANCY | reconciliation run | admin, operator |

## Environment variables

| Variable | Default | Meaning |
|---|---|---|
| `ConnectionStrings__Default` | local Postgres | PostgreSQL connection string |
| `DB_HOST` `DB_PORT` `DB_NAME` `DB_USER` `DB_PASSWORD` | – | alternative to the connection string (used by Render) |
| `Redis__ConnectionString` | localhost:6379 | Redis (`host:port` or `redis://…`); optional at runtime |
| `Jwt__Secret` | dev value | **Set a long random secret (32+ chars) in any shared environment** |
| `RateLimit__PerMinute` | 300 | per IP, `/api/**` |
| `Cors__Origins` | localhost:4200,8080 | allowed browser origins |
| `Demo__Seed` | true | create "Northwind Logistics" demo data on an empty database |
| `LOG_JSON` | false | JSON logs |
| `PORT` | 8080 | HTTP port |

Secrets are never committed: compose/k8s contain **demo-only** values to change before any real use.

## Tests

```
dotnet test backend/ShipGuard.Tests/ShipGuard.Tests.csproj
```

- `RiskModelTests`: AUTO_ROUTE / REVIEW / HOLD cases, band boundaries, explainability, cache-key normalization
- `WebhookSignatureTests`: valid / tampered / wrong secret / old timestamp / broken header
- `ApiFlowTests`: end to end on real PostgreSQL (Testcontainers) with **Redis deliberately unreachable**: auth required, auto-routed booking, HOLD, idempotent replay, key reuse with a different body, bad webhook signature, signed carrier event + de-duplication. Skipped automatically without Docker.

Load-test plan: k6 script hitting `POST /api/shipments` (unique keys) and `POST /api/risk/score` at 50 → 200 virtual users; watch p95 latency, `shipguard_risk_cache_total` hit ratio and rate-limit rejections. (Plan only, not implemented.)

## Security notes

JWT validated on every request, policy-based RBAC, every query scoped by the tenant id from the token, BCrypt passwords, DataAnnotations validation, ProblemDetails errors without stack traces, rate limiting, restricted CORS, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, audit log with IP and correlation id, webhook signature + replay window, no personal data in the risk cache or logs, no secrets in the repo. Not done: MFA, account lockout, CSP header, secret manager integration.

## Demo script (3-5 minutes)

1. **Login page** (30 s): brand, demo accounts, "a logistics simulation, the .NET twin of my Spring Boot project".
2. **Dashboard**: header shows tenant, short id, SANDBOX badge, user and role. KPIs, delay trend, risk distribution, activity feed.
3. **New shipment** Casablanca → Rabat, 5 kg → AUTO_ROUTE, BOOKED with a tracking number. **Retry with the same key** → "Replay detected": same shipment, no duplicate booking (idempotency).
4. **Carrier event**: open the shipment → "Send carrier event" (picked up) → timeline updates; "Send it twice" → PROCESSED then DUPLICATE (signed webhook + dedup).
5. **New shipment** Casablanca → Dubai, 1000 kg, value 200000, Sahara Cargo → HOLD, critical alert (toast + bell). A medium one (e.g. Casablanca → Berlin, 150 kg, value 8000) lands in **Risk review**: show the factors, approve with a note, open the assessment: reviewer identity + audit history.
6. **Reconciliation → Run**: matched / unmatched / discrepancy.
7. **Settings → Team**: change a role, then **Audit log** shows it. Mention Redis fallback: `docker compose stop redis` and everything still works.

## Portfolio notes

*Edit this section so it describes your real contribution. Interviewers value an honest, specific answer.*

- **Inspiration:** my PayGuard project (payments + fraud detection, Spring Boot + React). Same ideas (risk bands, review queue, idempotency, Redis fallback), new domain and stack.
- **What I built / extended myself:** *(write here, for example: the shipment state machine, signed carrier webhooks, the Redis fallback layer, reconciliation job, Angular design system and charts, tests, Docker/K8s/CI.)*
- **Challenges and lessons:** *(for example: keeping the cache key exactly consistent with what the model scores, idempotency with and without Redis, testing with Testcontainers.)*

## Screenshots

Run the app, then `cd scripts && npm i playwright && npx playwright install chromium && node screenshots.mjs`. Images are saved to `docs/screenshots/`.
