# API and Message Contracts

Stage 1 management routes are implemented by `services/control-api`. Stage 2A device/job contracts under `packages/contracts/v1/` are non-executable proposals: no corresponding route, agent, CA or handler exists.

## Rules

- HTTPS APIs use `/api/v1`; messages use a `schema_version` such as `1.0`. Breaking changes require a new major version and an ADR.
- IDs are opaque. The authenticated server context is authoritative for actor and tenant grants.
- Mutations require an idempotency key, request/correlation ID, authorization, validation, and audit result.
- Errors use RFC 9457 problem details without secrets or cross-tenant existence disclosure.
- Times are UTC RFC 3339. Stage 2 device contracts use canonical whole-second `Z` text; payload sizes, retry limits, and expiry are bounded.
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

An idempotency key is scoped by the server-authorized customer. Within that namespace, the stored record binds the operation, authenticated subject, lowercase SHA-256 canonical-request digest, response resource and sanitized result classification. Reuse by a changed operation, actor, payload or removal target returns generic audited `409` Problem Details; the same raw key in another authorized tenant creates an independent binding. New keys must contain 32–128 allow-listed characters and should carry at least 128 bits of randomness. Raw keys and request bodies are never written to logs or audit metadata. First-use requests are serialized per tenant so the configured `MaxRecordsPerTenant` ceiling is atomic; its current pre-production default is 100,000 records, and exhaustion returns an audited sanitized `429` without a domain mutation.

The `site.create.v1` canonical payload is a fixed-order UTF-8 JSON object containing the contract name, site name and time zone. Name and time zone are trimmed and Unicode-normalized to NFC; a missing or blank time zone becomes `Europe/London`. Validation limits apply to those canonical values. An authorized exact replay returns the original site. Mismatch appends `site.create.idempotency-conflict` without the key or request content.

The `membership.remove.v1` canonical payload is a fixed-order UTF-8 JSON object containing the contract name, target membership UUID and server-resolved user-identity UUID, or JSON `null` for a nonexistent target. The first authorized removal of an active target records `membership.removed`; an inactive or absent target records a stable successful `membership.remove.noop`. An authorized exact replay returns `204` without another domain change and records `membership.remove.replayed`. Mismatch records `membership.remove.idempotency-conflict` and returns sanitized `409`.

First use is serialized by tenant-scoped quota and key advisory locks derived from domain-separated SHA-256 projections. The tenant-local database key is the integrity backstop. The binding is claimed before the domain change; binding, change/no-op and audit commit atomically. Authorization is always re-evaluated before replay.

Migration 006 preserves valid Stage 1 rows whose keys contain 8–31 characters without rewriting, merging or deleting their tenant, operation, actor, request digest, resource or result binding. PostgreSQL's unvalidated check constraint grandfathers only those pre-existing rows and rejects every new or updated short key. A fully bound short row may be used only for an exact, currently authorized replay; a missing short binding is rejected as a new low-entropy request, and actor, operation, target or payload substitution still returns `409`. Pre-binding rows carrying the explicit `legacy-unbound` actor cannot replay and fail closed as a mismatch. The successful Stage 1 global primary key already made an applied migration-005 data set unambiguous; migration failure is retained for externally corrupted or genuinely ambiguous data. Idempotency rows currently have indefinite retention: no automatic deletion or approved cleanup authority exists, so short legacy evidence remains until a human-approved retention migration is introduced.

### Proposed Stage 2 device-trust surface — not implemented

| Method/path | Purpose | Required controls |
|---|---|---|
| `POST /api/v1/customers/{customerId}/enrolment-invitations` | Create invitation metadata and return raw token once | Human auth, customer/site membership and entitlement; server binds provider/customer/site/capabilities; idempotency, short TTL, audit |
| `POST /api/v1/device-enrolments:exchange` | Exchange raw invitation plus signed CSR for public device credential, origins and initial signed entitlement | Anonymous pre-enrolment edge; TLS, strict size/rate limits, token hash lookup, atomic single use, expiry/scope/capability/CSR proof; generic denial |
| `POST /api/v1/devices/{deviceId}/identity:renew` | Submit a new signed CSR | Existing active device certificate, exact device/tenant binding, overlap/rotation policy, revocation check, audit |
| `POST /api/v1/devices/{deviceId}/heartbeats` | Submit bounded liveness/declaration reference and receive the current signed entitlement | Active device certificate, exact scope, schema/rate limits; declaration is untrusted and cannot grant entitlement; response is a full `device-entitlement` snapshot |
| `POST /api/v1/devices/{deviceId}/work:poll` | Long-poll for at most one authorized envelope over outbound HTTPS | Active device; atomically re-authorize current entitlement/lifecycle/declaration before release; no direct NATS; bounded wait/backoff and generic empty result |
| `POST /api/v1/devices/{deviceId}/receipts` | Submit a signed device receipt | Active device identity matches tenant/device/job; signature, state transition, digest and idempotent replay checks |
| `POST /api/v1/customers/{customerId}/devices/{deviceId}:suspend` | Block device control activity pending investigation | Human permission/step-up policy, exact tenant, idempotency, fail-closed audit; no cross-tenant disclosure |
| `POST /api/v1/customers/{customerId}/devices/{deviceId}:revoke` | Permanently revoke identity/certificates | Strong permission/step-up, revocation fan-out, idempotency and audit; Stage 2A treats state as terminal |
| `POST /api/v1/customers/{customerId}/devices/{deviceId}:retire` | Permanently retire a decommissioned device | Strong permission, idempotency, evidence/retention and audit; no credential reuse |
| `GET /api/v1/customers/{customerId}/devices` | Tenant inventory list | Human auth, server-validated customer scope, RLS, bounded pagination |
| `GET /api/v1/customers/{customerId}/devices/{deviceId}` | Device details | Human auth and non-enumerating tenant authorization |
| `POST /api/v1/devices/{deviceId}/inventory-snapshots` | Future read-only inventory metadata | Stage 2C approval, active device identity, schema/size limits, untrusted-data handling |

Customer and device IDs in paths are selectors, never trusted scope. Device endpoints derive identity from validated certificate/authentication and require it to match the selected ID, database tenant, active lifecycle and current entitlement. Browser authentication cannot call device endpoints as a device, and a device certificate cannot create a human session. Missing, suspended, revoked, retired, expired or ambiguous state fails closed without resource enumeration.

### Authoritative entitlement sequence

1. Invitation redemption derives tenant, device and permitted scope only from the atomically redeemed server record and current subscription. The successful `enrolment-result` embeds the complete signed active `authoritative_entitlement`; its nested tenant/device IDs must equal the outer server-established IDs.
2. The agent verifies schema/format, signature/key status, tenant/device/entitlement lineage, monotonic revision, `issued_at < expires_at` and current validity before persisting the snapshot as last-known-good. The same revision is accepted only with an identical signed payload digest. A response with a substituted tenant, device, entitlement ID, revision, content or signer fails closed.
3. Each successful mutually authenticated heartbeat returns `200` with the complete current `device-entitlement` body, even when the revision is unchanged. This is the authoritative refresh path and avoids ambiguous cache/`304` behavior. Suspended, revoked or retired device identities receive a generic authorization denial rather than an entitlement.
4. A subscription change transaction creates one immutable higher entitlement revision and audit event. Partial removal returns a new active explicit list; complete removal returns `state=revoked` with empty lists. This entitlement state is distinct from device-lifecycle `revoked`. Server-side capability authorization uses the current row immediately. While the device identity remains active, the next bounded authority-refresh heartbeat may return the revoked snapshot but grants no telemetry/module capability; lifecycle revocation denies the connection itself. The device then discards now-unauthorized queued work.
5. During an outage, only an already verified unexpired last-known-good entitlement may be consulted. Expiry disables capability work; it does not authorize an offline grace period. The agent may continue the narrow authenticated heartbeat/recovery path when connectivity returns.
6. Entitlement is commercial authorization, while the latest declaration is untrusted support evidence. Effective capability is the intersection of active lifecycle, current server entitlement, reviewed catalogue, current local declaration/provider and policy. An unsupported entitled capability is reported with `entitlement_capability_unsupported`, is not enabled, and causes a future envelope to be rejected with `capability_not_supported`.
7. Before future work release, the server re-reads active lifecycle, current entitlement revision/capability and latest declaration in one authorization decision. Before handler entry, the agent requires the exact same capability and revision in its current unexpired verified snapshot. Existing work already delivered to an offline device cannot be recalled synchronously; its short expiry and the human-approved revocation/offline bound remain residual risk.

Entitlement lifetime, renewal cadence and any offline grace are not selected by Stage 2A. The design defaults to no post-expiry privilege and requires a human decision before Stage 2B constants are implemented.

### Enrolment control-origin normalization

`control_api_origins` is an exact ordered preference list of HTTPS origins. Each value is canonical lowercase `https://` plus a lowercase ASCII DNS name or canonical IPv4/bracketed IPv6 literal and an optional non-default port. It contains no credentials, path (including `/`), query or fragment; default `:443`, invalid/empty labels, trailing dots, Unicode/`xn--` lookalikes, percent encoding and non-canonical IP text are rejected. Agents compare parsed normalized origins, never substrings or suffixes, and do not derive trust from redirects, `Host` or forwarding headers.

There is intentionally no generic execute, shell, script, PowerShell, arbitrary-command, patch, tunnel, support-session or OPNsense endpoint. Stage 2A does not implement any listed route.

### Proposed device audit classification

Invitation creation/revocation/redemption, certificate issuance/renewal/revocation, device suspension/revocation/retirement, entitlement revision/revocation, entitlement substitution/downgrade denial, envelope release/rejection and terminal receipt are mandatory security audit events. Each retains the server-established tenant/provider/site as applicable, human or device actor class/opaque ID, correlation ID, action, resource type/ID, outcome, authenticated device/certificate reference and safe reason code. Raw invitation/token hash, CSR/certificate body, signature, envelope payload and provider telemetry are excluded. A pre-enrolment denial whose scope was not safely established is recorded as unestablished without looking up or disclosing a tenant. High-volume healthy heartbeats use bounded operational telemetry rather than one mandatory security event each; lifecycle, authorization, unsupported-entitlement and anomaly transitions remain audited.

## Signed `device.ping` envelope and receipt v1

The envelope contract is closed: `job_type=device.ping`, `job_type_version=1`, `required_capability=rmm.device_ping`, and `parameters={}`. It binds schema, job/intent/authorization, tenant, exact device, entitlement revision, payload digest, issue/not-before/expiry, nonce and signer key. It contains no algorithm selector or output/command field.

Canonical signed bytes are ASCII `NK-JOB-ENVELOPE-V1`, one NUL byte, then UTF-8 RFC 8785 JCS of all envelope properties except `signature`. `payload_digest` is unpadded base64url SHA-256 of JCS for `parameters`. `envelope_digest` in a receipt is unpadded base64url SHA-256 of the same domain-separated signed projection. The signer key ID selects an allow-listed verification profile; production signature algorithm/custody is deliberately not chosen.

Agent verification order: parse within strict limits and reject duplicate JSON keys/non-I-JSON; require supported schema/type/version and empty typed parameters; recompute payload digest; validate signature and key status; match authenticated tenant/device/audience and active lifecycle; require the exact entitlement revision/capability in the current unexpired verified snapshot and in the current local provider declaration; enforce time order/current window under approved skew; atomically reserve `(tenant, device, job, nonce, envelope_digest)` in durable replay storage; then invoke only the side-effect-free ping handler. Exact redelivery returns its persisted signed receipt. Any mismatched digest for an existing job/nonce is substitution and is rejected/audited before handler entry.

The receipt binds receipt/job/tenant/device IDs, status, device time, envelope digest, optional closed reason code, device certificate/key ID and signature. It has no free-form output. Receipt signing uses ASCII `NK-DEVICE-RECEIPT-V1`, NUL, and JCS of all properties except `signature`. State-transition, current-time, certificate-chain/revocation, authenticated scope, signature and replay checks are runtime responsibilities not expressible in JSON Schema.

### Later job-management surface — outside Stage 2

Stage 0's future human job-intent routes remain reserved for Stage 4: create an immutable typed intent, separately approve it where policy requires, cancel eligible undispatched work and read bounded receipt/status. Stage 2C may generate only a test/control-plane `device.ping` proof; it does not expose a browser job-creation surface or establish approval tiers for operational work.

## Internal NATS subject proposal

Subjects are server-generated opaque identifiers, for example `nk.internal.v1.tenant.<tenant_id>.device.<device_id>.work-available`. Only narrowly scoped control-plane services receive NATS credentials. Devices neither subscribe nor publish; they poll/submit through the HTTPS edge. Wildcard tenant subscriptions are limited to dedicated internal services. Payload authorization remains mandatory even when internal NATS ACLs pass.

## Contract evolution

Additive optional fields require defaults and compatibility tests. Signed payload canonicalization must be stable. Store original envelope bytes and digest for evidence. A deprecation window and fleet compatibility metric are required before retiring a version.
