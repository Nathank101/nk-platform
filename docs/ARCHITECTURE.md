# Architecture

## Context and principles

The control plane is a multi-tenant system, but endpoints and one OPNsense VM per customer form separate tenant data planes. Network reachability never substitutes for authenticated, authorized application access. All endpoint and gateway control sessions are outbound initiated.

## Implemented Stage 1 flow

```mermaid
flowchart LR
  B["Browser"] -->|"HttpOnly development session or future OIDC session"| P["Next.js portal"]
  P -->|"server-side typed HTTPS request"| A["ASP.NET Core API"]
  IDP["Future production OIDC provider"] -->|"validated issuer, audience and subject"| A
  A -->|"subject + explicit provider/customer scope"| Z["Authorization service"]
  Z -->|"transaction-local context"| R["NOBYPASSRLS database role"]
  R -->|"forced RLS"| DB[("PostgreSQL")]
  A -->|"bounded event through insert-only role"| AUD["Append-only audit events"]
```

The development identity selector is available only when both the portal/API run in Development and explicit development authentication is enabled. It supplies no roles. The API resolves memberships and database scope. Platform-wide reads use a separate role and require a platform-administrator membership; audit writes use a separate insert-only role.

Audit scope is a separate server-established request context. A confirmed customer/provider membership establishes that effective scope before a successful response or an own-scope denial is audited. A route, query, body or header identifier never establishes it. Cross-tenant and missing-context attempts therefore retain an explicit `unestablished` scope, while platform-administrator access is labelled `platform` rather than falsely attributed to a tenant. The requested resource UUID may still appear as the event's resource identifier without becoming the effective tenant.

## Logical components

| Component | Responsibility | Security boundary |
|---|---|---|
| Next.js portal | Technician UX; no direct infrastructure credentials | Untrusted browser input |
| ASP.NET Core control API | Authentication context, authorization, tenant-scoped CRUD | Internet/API edge to control plane |
| Job orchestrator | Validate policy, sign dispatch envelope, track lifecycle | High-trust signing boundary |
| PostgreSQL | Durable tenant/config/job/audit metadata with RLS | Data tier |
| NATS JetStream | Versioned commands/events with tenant-scoped subjects and ACLs | Asynchronous trust boundary |
| Redis (optional) | Presence, rate-limit and short-lived coordination only | Ephemeral data tier; never authority |
| Windows agent | Inventory, policy cache, later allow-listed job handlers | Customer endpoint; hostile-capable |
| Gateway controller | Desired-state coordination, not public OPNsense admin proxy | Control plane to tenant gateway |
| Per-tenant OPNsense VM | Future tenant network enforcement | Isolated customer data plane |
| Artifact/update service | Signed agent packages and metadata | Software supply-chain boundary |
| External identity/support services | Authentication and optional support session brokering | Third-party boundary |

## Trust boundaries and data flows

```mermaid
flowchart LR
  B["Technician browser"] -->|"OIDC session + HTTPS"| P["Portal / API edge"]
  IDP["External identity provider"] -->|"signed identity claims"| P
  P -->|"server-derived tenant context"| API["Control API"]
  API -->|"tenant-scoped transaction + RLS context"| DB[("PostgreSQL")]
  API -->|"validated intent"| JO["Job orchestrator / signing boundary"]
  JO -->|"signed versioned envelope"| NATS[("NATS JetStream")]
  E["Windows endpoint"] -->|"outbound mTLS control session"| NATS
  G["Tenant gateway connector"] -->|"outbound mTLS control session"| NATS
  E -->|"inventory and receipts"| API
  G -->|"status and receipts"| API
  E -.->|"future WireGuard data plane"| FW["Per-tenant OPNsense VM"]
  FW -.->|"private admin path only"| GC["Gateway operations boundary"]
  API -->|"append + integrity checkpoint"| AUD["Audit evidence store"]
  ART["Signed update service"] -->|"manifest + artifact"| E
```

This is a target-state trust-boundary view. Stage 1 implements only the browser, portal, API, OIDC validation abstraction, PostgreSQL/RLS and audit portions; endpoint, gateway, job, update, NATS operational and WireGuard flows remain unimplemented. Dashed arrows specifically denote the future data-plane/administrative network paths.

### Core flows

1. A browser authenticates via an approved identity provider. The API derives actor and tenant grants from validated server-side claims; request tenant identifiers are only resource selectors.
2. PostgreSQL transactions set transaction-local actor/tenant context, and RLS independently filters and validates rows. Platform-wide operations use separately reviewed roles.
3. A technician creates typed job intent. Authorization/approval produces an immutable job version; the signing service signs a target-bound, expiring envelope. NATS ACLs constrain publishers and consumers. The agent verifies locally before any handler can run and returns a signed receipt.
4. An endpoint enrols using a one-time token over TLS, generates its key locally, submits only a public-key proof, and receives a short-lived certificate. Redemption is atomic.
5. Policies are signed/versioned. Agents stage, validate and commit them, retain last-known-good state, and roll back after failed health criteria.

Flows 3–5 are future requirements only and have no Stage 1 executable implementation.

## Tenant isolation

Every customer-child row carries `tenant_id`; composite tenant keys are required when later tables introduce cross-row customer references. The customer UUID is the tenant root, while provider/platform memberships are explicitly classified scoped records. API authorization and PostgreSQL RLS enforce the implemented Stage 1 separation. Future NATS subjects/credentials, cache keys, object-store prefixes, observability access, and operational tooling must enforce the same boundary. Shared tables must be explicitly classified as platform-global.

## Availability and recovery

Production requires at least two UK regions. The exact active/active versus active/passive design depends on human-approved RPO/RTO and database strategy. Agents tolerate control-plane loss using bounded last-known-good policy and queued, size-limited telemetry. Expired jobs never become executable after reconnection. Regional failover must not create duplicate execution; job nonces and durable outcome state remain authoritative.

## Local development

`infra/local/compose.yaml` provides loopback-only PostgreSQL, NATS JetStream, optional Redis, and opt-in Stage 1 migration/API/portal services with health checks. It contains no production secrets, TLS claims, production topology, gateway, WireGuard, job processing or OPNsense emulation. Local Compose is a convenience boundary, not evidence of production security.

## Unsafe or unrealistic assumptions challenged

- Two regions alone do not provide resilience; independently tested backups, quorum/failover behavior, identity and signing dependencies, and operator procedures are required.
- A single shared PostgreSQL database plus RLS is strong only with constrained roles and continuous tests; consider stronger isolation tiers for regulated tenants.
- Device identity cannot prove a device is healthy. Malicious endpoints remain untrusted and telemetry is evidence, not truth.
- Signing jobs does not make dangerous intent safe; policy, approvals, target limits, handler design, and rollback are also required.
- A per-customer OPNsense VM improves isolation but creates substantial lifecycle, capacity, upgrade, backup, and incident-response burden.
- MeshCentral evaluation must cover upstream security, tenancy, consent, session recording, update provenance, and isolation; integration is not automatic approval.
