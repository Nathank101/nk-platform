# Stage 2: Device trust and read-only control-channel foundation

## Authorization boundary

Stage 2 is split into separately approved slices. Stage 2A is formally approved as the internal architecture and contract baseline. ADR-0018 authorizes only the bounded Stage 2B control-plane and simulator scope described below.

| Slice | Scope | Explicitly excluded | Entry gate |
|---|---|---|---|
| 2A — design | Architecture, threat model, ADRs, proposed data/API models, JSON Schemas, fixtures, licence registry and contract tests | Runtime agent/API/CA, migrations, key generation, NATS device access, job dispatch or execution | Completed and approved by ADR-0018 |
| 2B — bounded enrolment foundation | Control-plane enrolment endpoints, tenant-scoped database entities/migrations and device simulators using fictional development data | Real Windows Service, continuous endpoint runtime, Stage 2C, production certificates/CA, customer data/preview, jobs, inventory, patching, remote support, tunnels and gateway control | Authorized by ADR-0018; unresolved development choices still require reviewed decisions |
| 2C — read-only proof | Future capability-gated read-only inventory and the sole harmless typed `device.ping` proof job with signed receipts/replay protection | Arbitrary scripts, shell/PowerShell, patch changes, remote support, tunnels and gateway control | Human approval of verified 2B and job/replay decisions |

No slice authorizes real customer data, customer preview or production deployment.

**Do not begin Stage 2B without explicit approval. ADR-0018 supplies that approval only within the bounded control-plane, database and simulator scope above. Do not begin Stage 2C without a completed Stage 2B review and explicit approval.**

Nathan Kinnersley approved Stage 2A and the bounded Stage 2B entry gate on 13 August 2026 as product owner, interim security owner and current milestone approver. This is not independent separation of duties. An independent security assessment remains mandatory before customer preview. See [ADR-0018](decisions/0018-stage2a-closeout-and-bounded-stage2b-authorization.md).

## Stage 2A design decisions

- Windows 11 x64 is the first real endpoint. One signed base agent will expose versioned platform/capability-provider interfaces so later Windows Server, ARM64, macOS and Linux support does not require separate commercial agents.
- The device generates and retains its private key. Windows uses a non-exportable machine-scope CNG key where supported; TPM backing is preferred but optional. The control plane receives a PKCS #10 CSR whose signature proves possession, never a private key.
- An enrolment invitation contains a cryptographically random token returned only once. Only its hash is stored. It is single-use, short-lived and bound server-side to provider, customer, site, expiry and permitted capabilities. Redemption and device creation must be atomic.
- The development profile may use a local CA behind `IDeviceCertificateAuthority`. Production CA/HSM, certificate algorithm, lifetime, rotation, revocation distribution and disaster recovery remain blocked human decisions.
- Device identities are independent of human identities and have `active`, `suspended`, `revoked` and `retired` lifecycle states. Only `active` may enrol-renew, heartbeat, receive work or submit receipts. The other states fail closed; reactivation semantics remain unapproved.
- Agents connect outbound to an exact list of normalized HTTPS origins, eventually on port 443. Origins contain no credentials/path/query/fragment and are not inferred from redirect or proxy headers. Agents never connect to PostgreSQL, Redis or NATS. NATS remains an internal service-to-service transport.
- Commercial subscriptions are expanded by the control plane into explicit, signed, revisioned device entitlements. The complete initial snapshot is returned at enrolment and the complete current snapshot at every successful heartbeat. Agent-declared capability support is diagnostic input and never authorization.
- The job contract accepts only `device.ping` version 1 in this stage family. No generic command, shell, PowerShell or free-form executable field exists.

## Trust and interface boundaries

The future base service owns identity, transport, entitlement caching, update verification and policy state. Replaceable providers implement narrow interfaces:

| Interface | Responsibility | Stage 2A status |
|---|---|---|
| `IDeviceKeyStore` | Local key generation and signing without export | Design only |
| `IDeviceCertificateAuthority` | CSR validation, issuance, renewal and revocation | Design only; local-development adapter may follow in 2B |
| `IControlChannel` | Authenticated outbound HTTPS exchange | Design only |
| `ICapabilityProvider` | Declare technical support; never authorize itself | Design only |
| `IInventoryProvider` | Produce bounded read-only inventory | Deferred to 2C |
| `IJobHandler<T>` | Handle one reviewed typed job | Only future `device.ping` in 2C |
| `IPatchProvider` | Assess/install through WUA, WinGet or a reviewed vendor adapter | Deferred beyond 2C |
| `IRemoteSupportProvider` | Broker a reviewed remote-support product | Deferred; MeshCentral evaluation only |
| `ITunnelProvider` | Manage a reviewed WireGuard data-plane adapter | Deferred |
| `IGatewayProvider` | Manage isolated OPNsense through a private path | Deferred |

Provider failures cannot expand entitlement. Unknown provider, capability, schema major, signer key, lifecycle state or job type fails closed.

## Contract catalogue

Stage 2A adds version 1 JSON Schemas under `packages/contracts/v1/` for invitation metadata, CSR enrolment request, enrolment result, capability declaration, entitlement, heartbeat, signed `device.ping` envelope and device receipt. Examples use reserved `.invalid` domains and obvious placeholders; they are never usable credentials.

Schema plus repository format validation proves structure, canonical UUID/UTC timestamp/HTTPS-origin syntax, bounds and closed vocabulary. Database and cryptographic checks remain mandatory: token hash match and atomic redemption; authenticated tenant/device/entitlement-lineage binding; membership/current-subscription lookup; lifecycle state; CSR proof; certificate chain and revocation; time ordering, current-time/clock-skew policy; signature verification; declaration/provider intersection; canonical digests; nonce replay reservation; and receipt transition rules.

## Stage 2A acceptance criteria

1. Every required Stage 2A document, ADR, schema, fixture and component-registry field exists and all local links resolve.
2. All schemas parse and every positive fixture validates. Negative syntax/version/capability, UUID, impossible/non-canonical timestamp and malformed/non-normalized origin fixtures fail; runtime-only expiry, authenticated-scope/substitution and unsupported-local-capability fixtures are labelled and tested as requirements, never mistaken for schema protection.
3. Architecture diagrams show the device HTTPS edge and no direct device connection to NATS, Redis or PostgreSQL.
4. The proposed data model has tenant-bound invitations, identities, certificate history, lifecycle, capability declarations/entitlements and replay state, with no migration.
5. Threat tests cover stolen invitations, malicious devices, key theft, certificate failure, entitlement escalation, replay/substitution, stale policy, update compromise and control-plane outage.
6. Component candidates have upstream source, verified licence, obligations, support/update/telemetry notes, replacement boundary and explicit approval state.
7. Stage 1 release checks and Stage 2A contract checks pass, `git diff --check` passes, and review confirms there is no runtime agent, endpoint, migration, key or job handler.

## Stage 2B authorized acceptance criteria — bounded enrolment foundation

1. Versioned control-plane enrolment endpoints and forward-only migrations implement only invitation creation/redemption, simulated device identity/certificate metadata and the approved lifecycle fields. No Windows Service, job, inventory or continuous endpoint runtime is added.
2. At least 100 concurrent simulator redemption attempts against one invitation yield exactly one device identity and 99 generic denials; wrong provider/customer/site/capability, expired, reused and malformed tokens yield no device.
3. Simulator-held private keys never enter API payloads, logs, database rows, fixtures or audit metadata. Only CSR/public material crosses the simulated device boundary.
4. Tenant context is derived from authenticated server-side authority. Cross-tenant invitation, site, device and certificate-metadata reads and writes fail at service and RLS layers without confirming foreign-resource existence.
5. Enrolment state changes are idempotent where applicable and append required audit events with actor, effective scope, target, correlation ID, database timestamp, outcome and integrity evidence before success is returned.
6. Any development-only certificate adapter is isolated, clearly non-production and exercised only by local simulators. Production certificate profiles, CA/HSM custody, signing and distribution remain blocked.
7. Fresh and upgrade migrations, API/configuration tests, race/replay tests, simulator contract tests, repository CI and a targeted security review pass. Stage 2B then requires explicit human approval before Stage 2C.

## Stage 2C measurable proposal — not authorized

1. Read-only inventory is bounded, schema-versioned and treated as untrusted endpoint evidence; cross-tenant and oversized/malformed input tests pass.
2. The only executable contract is `device.ping` version 1 with an empty parameter object and no subprocess, script, file, network-route or configuration side effects.
3. Unknown/modified/expired/not-yet-valid/wrong-tenant/wrong-device/wrong-entitlement-revision/wrong-capability/unsupported-provider/unsigned jobs are rejected before handler dispatch; the server also rechecks the current entitlement and declaration immediately before release.
4. Nonces and terminal outcomes survive process/device restart; 10,000 replay attempts produce no second handler invocation.
5. Matching re-delivery returns the original signed receipt; mismatched substitution is rejected and audited.
6. Outage recovery never executes expired queued work and never bypasses current suspension/revocation.

## Human decisions still blocking implementation

- A later real Windows Service approval and its supported Windows 11 editions/build floor.
- Enrolment invitation lifetime, throttling and recovery/re-enrolment policy.
- Development and production certificate/signature profiles, CA/HSM provider, custody, rotation, revocation delivery, clock skew and offline grace.
- Capability/bundle commercial definitions, pricing, trial/suspension behavior and authoritative subscription source.
- Device/inventory/heartbeat data classification, collection minimization, retention and deletion.
- Code-signing identity, release channel, update trust root, rollback/emergency-stop owners and support lifecycle.
- Stage 2C approval, replay-retention period and audit/output retention for `device.ping`.
- Any incorporation of MeshCentral/MeshAgent, osquery, OPNsense/WireGuard components, proprietary vendor adapters or other copyleft/source-available/commercial software.

Production OIDC/BFF and immutable issuer-plus-subject identities, secrets management, CA/HSM and release-signing custody, immutable application bases, signed provenance, UK hosting, two-region recovery, retention, audit WORM/checkpointing and independent testing remain open production blockers. Complete API-process, migration-identity and PostgreSQL-superuser compromise remain trusted-boundary risks. ADR-0018 does not silently resolve or accept them for production.
