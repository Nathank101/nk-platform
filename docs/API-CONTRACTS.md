# API and Message Contracts

Stage 1 management routes are implemented by `services/control-api`; future device/job contracts under `packages/contracts/v1/` remain non-executable proposals.

## Rules

- HTTPS APIs use `/api/v1`; messages use a `schema_version` such as `1.0`. Breaking changes require a new major version and an ADR.
- IDs are opaque. The authenticated server context is authoritative for actor and tenant grants.
- Mutations require an idempotency key, request/correlation ID, authorization, validation, and audit result.
- Errors use RFC 9457 problem details without secrets or cross-tenant existence disclosure.
- Times are UTC RFC 3339. Payload sizes, retry limits, and expiry are bounded.
- Consumers reject unknown major versions and fail closed on unknown job types/fields where schema says so.

## Proposed HTTP surface

### Implemented Stage 1 management surface

| Method/path | Purpose | Scope |
|---|---|---|
| `GET /health/live` | Process liveness without dependency details | Anonymous |
| `GET /health/ready` | PostgreSQL readiness without credentials/details | Anonymous |
| `GET /api/v1/context` | Authenticated identity and server-authorized scopes | Authenticated |
| `GET /api/v1/service-providers` | Platform provider directory | Platform administrator |
| `GET /api/v1/providers/{id}/customers` | Provider customer directory | MSP administrator/technician |
| `GET /api/v1/customers/{id}` | Customer summary | Authorized customer scope |
| `GET/POST /api/v1/customers/{id}/sites` | Read/create sites | Read roles / administrator roles |
| `GET /api/v1/customers/{id}/memberships` | Membership directory | Authorized customer scope |
| `DELETE /api/v1/customers/{id}/memberships/{membershipId}` | Remove membership | MSP/customer administrator |
| `GET /api/v1/customers/{id}/audit-events` | Read tenant audit evidence | Authorized customer scope |

All Stage 1 routes except health and Development-only OpenAPI use fallback authenticated authorization. Mutation endpoints require `Idempotency-Key` and commit their domain audit event in the same database transaction. Caller-supplied scope identifiers are selectors and are independently checked against database memberships/RLS.

#### Stage 1 idempotency binding

One idempotency key has one global Stage 1 binding. The stored record binds the server-authorized customer, operation, authenticated subject, lowercase SHA-256 canonical-request digest, response resource and sanitized result classification. A reused key with a changed tenant, operation, actor, payload or removal target returns generic `409` Problem Details. RLS prevents a cross-tenant collision from exposing the original binding or result. Raw keys and request bodies are never written to logs or audit metadata.

The `site.create.v1` canonical payload is a fixed-order UTF-8 JSON object containing the contract name, site name and time zone. Name and time zone are trimmed and Unicode-normalized to NFC; a missing or blank time zone becomes `Europe/London`. Validation limits apply to those canonical values. An authorized exact replay returns the original site. Mismatch appends `site.create.idempotency-conflict` without the key or request content.

The `membership.remove.v1` canonical payload is a fixed-order UTF-8 JSON object containing the contract name, target membership UUID and server-resolved user-identity UUID, or JSON `null` for a nonexistent target. The first authorized removal of an active target records `membership.removed`; an inactive or absent target records a stable successful `membership.remove.noop`. An authorized exact replay returns `204` without another domain change and records `membership.remove.replayed`. Mismatch records `membership.remove.idempotency-conflict` and returns sanitized `409`.

First use is serialized by a transaction-scoped PostgreSQL advisory lock derived from a domain-separated SHA-256 projection of the key and protected by the globally unique database key. The binding is claimed before the domain change; binding, change/no-op and audit commit atomically. Authorization is always re-evaluated before replay. High-entropy operation-unique keys are required because key reuse across authorized tenants deliberately conflicts.

### Future device/job surface

| Method/path | Purpose | Required controls |
|---|---|---|
| `POST /api/v1/enrolments` | Create one-time token metadata | Tenant admin, short TTL policy, audit; raw token returned once |
| `POST /api/v1/enrolments:redeem` | Bind locally generated public identity | Atomic single use, audience/tenant/proof validation, rate limit |
| `GET /api/v1/devices` | Tenant inventory list | Server-derived tenant, RLS, bounded pagination |
| `GET /api/v1/devices/{id}` | Device details | Non-enumerating tenant authorization |
| `POST /api/v1/job-intents` | Create typed intent | Catalogue/schema/policy validation, idempotency, audit |
| `POST /api/v1/job-intents/{id}:approve` | Approve frozen version | Step-up auth, separation-of-duty policy, audit |
| `POST /api/v1/job-intents/{id}:cancel` | Cancel undispatched/eligible work | Authorization; cancellation is not guaranteed after execution begins |
| `GET /api/v1/job-instances/{id}` | Read status/receipt | Tenant authorization, bounded output references |
| `POST /api/v1/device-receipts` | Submit signed status | Device mTLS identity must match tenant/device/job target |
| `POST /api/v1/inventory-snapshots` | Submit inventory metadata | Device identity, schema/size limits, untrusted-data handling |

There is intentionally no generic execute, shell, script, PowerShell, or arbitrary-command endpoint.

## Signed job envelope v1

The canonical signed bytes and algorithms require cryptographic review. The signature covers at least: schema version, job instance ID, immutable intent digest, tenant, exact target device identity, job type/version, typed parameters digest/content, issuer, issued/not-before/expires times, unique nonce, authorization/approval reference, and signer key ID. Transport headers are not trusted substitutes.

Agent verification order: parse within limits; require supported version/type; validate signature and key status; match tenant/device/audience; enforce time window with approved clock-skew policy; atomically reserve nonce/job ID in durable replay storage; validate local policy and parameters; only then invoke a specific handler. Every rejection produces a bounded signed receipt when safe.

## NATS subject proposal

Subjects are server-generated opaque identifiers, for example `nk.v1.tenant.<tenant_id>.device.<device_id>.jobs` and `.receipts`. Per-device credentials may subscribe only to their command subject and publish only allowed receipt/telemetry subjects. Wildcard tenant subscriptions are limited to dedicated services. Payload authorization remains mandatory even when NATS ACLs pass.

## Contract evolution

Additive optional fields require defaults and compatibility tests. Signed payload canonicalization must be stable. Store original envelope bytes and digest for evidence. A deprecation window and fleet compatibility metric are required before retiring a version.
