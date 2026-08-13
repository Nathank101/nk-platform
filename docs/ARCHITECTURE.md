# Architecture

## Context and principles

The control plane is a multi-tenant system, but endpoints and one OPNsense VM per customer form separate tenant data planes. Network reachability never substitutes for authenticated, authorized application access. All endpoint and gateway control sessions are outbound initiated. Public device traffic terminates at an authenticated HTTPS edge; a device never receives database, Redis or NATS credentials.

## Implemented Stage 1 flow

```mermaid
flowchart LR
  B["Browser"] -->|"HttpOnly development session or future OIDC session"| P["Next.js portal"]
  P -->|"server-side typed HTTPS request"| A["ASP.NET Core API"]
  IDP["Future production OIDC provider"] -->|"validated issuer, audience and subject"| A
  A -->|"subject + explicit provider/customer scope"| Z["Authorization service"]
  Z -->|"transaction-local context through role-specific login"| R["NOBYPASSRLS database role"]
  R -->|"forced RLS"| DB[("PostgreSQL")]
  A -->|"bounded event through insert-only role"| AUD["Append-only audit events"]
```

The development identity selector is available only when both the portal/API run in Development and explicit development authentication is enabled. It supplies no roles. The API resolves memberships and database scope. Application, platform-read and audit-write paths use distinct non-inheriting runtime database logins with exactly one group-role membership; startup rejects elevated or cross-role credentials. The bootstrap/schema-owner credential exists only in the one-shot migration process. A separate high-entropy capability authenticates transaction-bound subject/tenant/provider/correlation context into protected tables; caller-settable GUCs are not authority. Platform-wide reads still require a platform-administrator membership.

Audit scope is a separate server-established request context. A confirmed customer/provider membership establishes that effective scope before a successful response or an own-scope denial is audited. A route, query, body or header identifier never establishes it. Cross-tenant and missing-context attempts therefore retain an explicit `unestablished` scope, while platform-administrator access is labelled `platform` rather than falsely attributed to a tenant. The requested resource UUID may still appear as the event's resource identifier without becoming the effective tenant.

## Logical components

| Component | Responsibility | Security boundary |
|---|---|---|
| Next.js portal | Technician UX; no direct infrastructure credentials | Untrusted browser input |
| ASP.NET Core control API | Authentication context, authorization, tenant-scoped CRUD | Internet/API edge to control plane |
| Job orchestrator | Validate policy, sign dispatch envelope, track lifecycle | High-trust signing boundary |
| PostgreSQL | Durable tenant/config/job/audit metadata with RLS | Data tier |
| NATS JetStream | Internal service-to-service commands/events with tenant-scoped subjects and ACLs | Internal asynchronous trust boundary; never device-facing |
| Redis (optional) | Presence, rate-limit and short-lived coordination only | Ephemeral data tier; never authority |
| Windows base agent | Identity, outbound HTTPS, entitlement/LKG cache and later replaceable providers | Customer endpoint; hostile-capable |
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
  JO -->|"internal signed-envelope event"| NATS[("Internal NATS JetStream")]
  NATS -->|"internal delivery only"| DE["Device HTTPS edge"]
  E["Windows endpoint"] -->|"outbound HTTPS / future mTLS on 443"| DE
  G["Tenant gateway connector"] -->|"outbound authenticated HTTPS"| DE
  DE -->|"authenticated, scoped application request"| API
  E -.->|"future WireGuard data plane"| FW["Per-tenant OPNsense VM"]
  FW -.->|"private admin path only"| GC["Gateway operations boundary"]
  API -->|"append + integrity checkpoint"| AUD["Audit evidence store"]
  ART["Signed update service"] -->|"manifest + artifact"| E
```

This is a target-state trust-boundary view. Stage 1 implements only the browser, portal, API, OIDC validation abstraction, PostgreSQL/RLS and audit portions. Stage 2A defines the device HTTPS edge and contracts but implements none of them. Endpoint, gateway, job, update, operational NATS and WireGuard flows remain unimplemented. Dashed arrows specifically denote future data-plane/administrative network paths.

NATS can notify a future HTTPS edge that work is available, but only the edge holds internal NATS credentials. The edge re-authorizes the authenticated device, lifecycle, tenant, entitlement and job before returning an envelope. NATS subject names and delivery are not authority.

### Core flows

1. A browser authenticates via an approved identity provider. The API derives actor and tenant grants from validated server-side claims; request tenant identifiers are only resource selectors.
2. PostgreSQL transactions establish actor/tenant context through a capability-authenticated security-definer function, and RLS independently filters and validates rows from that protected transaction record. Platform-wide and audit operations use separate least-privilege logins. A database credential alone cannot forge the context, but the API holds both inputs and remains the trusted context authority; RLS is not claimed to contain compromise of the complete API process.
3. A technician creates typed job intent. Authorization/approval produces an immutable job version; the signing service signs a target-bound, expiring envelope. Internal NATS ACLs constrain services. The device fetches through outbound authenticated HTTPS and verifies locally before any handler can run. Stage 2C may prove this only with side-effect-free `device.ping`; broader jobs remain Stage 4.
4. An endpoint receives a one-time invitation over an out-of-band channel, generates its key locally, and exchanges the raw token plus a signed PKCS #10 CSR over TLS. The server hashes/compares the token, derives provider/customer/site and permitted capabilities from its invitation record, verifies CSR possession, and atomically consumes the invitation while creating a device/certificate/audit record. Only public certificate material, normalized HTTPS origins and the full initial signed entitlement return; private key material never crosses the endpoint boundary.
5. Each successful authenticated heartbeat returns the complete current signed entitlement. Subscription removal changes server authorization immediately and produces a higher reduced/revoked revision for the next contact. The agent binds snapshots to its tenant/device/entitlement lineage, rejects downgrade/substitution and stops capability work when its last-known-good snapshot expires.
6. Policies are signed/versioned. Agents stage, validate and commit them, retain last-known-good state, and roll back after failed health criteria.

Flows 3–5 are design/future requirements only and have no Stage 2A executable implementation.

### Stage 2A device trust boundaries

1. **Invitation administration:** an authenticated human may request an invitation only in an authorized customer/site. The route ID is a selector; the server establishes provider and tenant. Only a hash survives after the raw token is returned once.
2. **Untrusted pre-enrolment edge:** possession of an invitation is insufficient. The exchange enforces expiry, single-use atomicity, server-bound scope/capabilities and CSR proof, with generic denial and throttling.
3. **Device identity edge:** certificate authentication establishes a candidate device ID, then database state and RLS establish tenant, lifecycle and entitlements. Certificate identity never grants a human session.
4. **Capability boundary:** commercial bundle, server entitlement, agent declaration and installed provider are distinct. Effective authority is their fail-closed intersection; `everything` never becomes a wildcard.
5. **Cryptographic boundary:** key-store, development CA and job signer are separate interfaces/roles. A development CA is replaceable and is not a production HSM decision.

## Tenant isolation

Every customer-child row carries `tenant_id`; composite tenant keys are required when later tables introduce cross-row customer references. The customer UUID is the tenant root, while provider/platform memberships are explicitly classified scoped records. API authorization and PostgreSQL RLS enforce the implemented Stage 1 separation. Device invitations, identities, certificates, declarations, entitlements, work and receipts require the same RLS/composite-key boundary. Internal NATS subjects/credentials, cache keys, object-store prefixes, observability access, and operational tooling must enforce it too. Shared tables and product catalogues must be explicitly classified as platform-global.

## Availability and recovery

Production requires at least two UK regions. The exact active/active versus active/passive design depends on human-approved RPO/RTO and database strategy. Agents tolerate control-plane loss using bounded last-known-good policy/entitlement and queued, size-limited telemetry. Offline state never grants a newly purchased or elevated capability. Suspended/revoked state must converge within an approved fail-closed bound, which cannot be chosen until availability and revocation policy are approved. Expired jobs never become executable after reconnection. Regional failover must not create duplicate execution; job nonces and durable outcome state remain authoritative.

## Local development

`infra/local/compose.yaml` provides loopback-only PostgreSQL, NATS JetStream, optional Redis, and opt-in Stage 1 migration/API/portal services with health checks. Stage 2A does not change Compose. It contains no device edge/agent, CA, production secrets, TLS claims, production topology, gateway, WireGuard, job processing or OPNsense emulation. Local Compose is a convenience boundary, not evidence of production security.

## Unsafe or unrealistic assumptions challenged

- Two regions alone do not provide resilience; independently tested backups, quorum/failover behavior, identity and signing dependencies, and operator procedures are required.
- A single shared PostgreSQL database plus RLS is strong only with constrained roles and continuous tests; consider stronger isolation tiers for regulated tenants.
- Device identity cannot prove a device is healthy. Malicious endpoints remain untrusted and telemetry is evidence, not truth.
- Signing jobs does not make dangerous intent safe; policy, approvals, target limits, handler design, and rollback are also required.
- A per-customer OPNsense VM improves isolation but creates substantial lifecycle, capacity, upgrade, backup, and incident-response burden.
- MeshCentral evaluation must cover upstream security, tenancy, consent, session recording, update provenance, and isolation; integration is not automatic approval.
- A single base agent reduces release variants but remains a privileged attack surface; provider isolation, least privilege and an emergency-disable path still require implementation evidence.
- TPM-backed keys reduce export risk but do not prove the running agent or operating system is trustworthy. Making TPM mandatory would also exclude otherwise supportable devices and needs a commercial decision.
- HTTPS on port 443 improves deployability, not authorization. Proxy interception, TLS termination, certificate identity and forwarded metadata need explicit threat review.
