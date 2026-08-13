# Roadmap and Stage Gates

Each stage requires explicit approval, evidence for every criterion, threat-model review, and no unresolved critical/high security finding except time-bounded acceptance by the named security owner. Later dates are intentionally not promised. Stage completion never authorizes the next stage.

## Stage 0 — Foundations (completed)

Acceptance: required documents/ADRs/scaffold exist; trust boundaries and flows are documented; logical model and v1 contracts are proposed; Stages 1–9 have measurable gates; placeholder/config checks pass; no operational RMM, patch, remote shell, WireGuard routing, or OPNsense configuration exists; inconsistencies and human decisions are recorded.

Security tests: required-file/phrase check; obvious-secret scan; prohibited operational-code scan; manual consistency review across tenant, identity, jobs, outage, rollback, and regional requirements.

## Stage 1 — Identity, tenancy, audit foundation (completed)

Deliver a tenant-aware portal/API skeleton, the production OIDC and BFF security boundary, authorization foundation, PostgreSQL migrations/RLS, append-only audit pipeline, and provider-neutral CI supply-chain baseline. Production IdP integration and customer use remain explicitly deferred. No agent control.

Acceptance criteria:

- 100% tenant-owned tables have reviewed RLS `USING` and `WITH CHECK`, composite tenant FKs, and migration tests.
- Every API route is classified; protected routes derive tenant/actor from validated identity and emit correlated audit outcomes.
- Two-tenant integration suite proves forbidden reads/writes/joins/enumeration and connection-pool context reset.
- Internal-milestone ownership, MFA/step-up principles, BFF session boundary, fixed Stage 1 role boundary, break-glass principles, risk acceptance and toolchain versions are approved in ADR-0009. Exact production settings and providers remain trigger-bound deferrals.
- Provider-neutral CI enforces pinned lockfiles, baseline secret/static/dependency scans, deterministic manifests, unsigned SBOMs and evidence packaging. Signed provenance remains mandatory before artifact publication or deployment but is not claimed for Stage 1.

Security tests: cross-tenant matrix, IDOR, forged claims, role escalation, CSRF/session fixation, SQL injection, pool leakage, audit modify/delete/reorder detection, CI credential/dependency compromise simulation.

## Stage 2 — Device trust and read-only control proof

Stage 2 is split so architecture approval cannot be mistaken for runtime approval. [STAGE-2.md](STAGE-2.md) is authoritative for the detailed boundary.

### Stage 2A — architecture, contracts and reuse governance (completed and approved)

Acceptance criteria:

- Device HTTPS/data flows, identities, invitation atomicity, lifecycle, entitlement/declaration separation, modular provider interfaces and human gates are documented without runtime code or migration.
- All eight versioned contracts parse; positive and schema-negative fixtures behave as declared, while runtime-only expiry/scope/crypto checks are explicitly labelled.
- Threat model covers stolen invitations, CSR/key substitution, malicious device, entitlement escalation, replay/substitution, CA/update compromise, direct internal-service access and outage/LKG behavior.
- Component registry records primary upstream/licence evidence, obligations, support/telemetry/update notes, replacement boundary and approval state; Tactical RMM remains blocked without written commercial permission.
- Stage 1 release checks, new contract checks, links and whitespace pass; diff review confirms no agent, device endpoint, migration, CA, signer or job handler.

Security tests: malformed/unknown-version/unknown-field/capability contract negatives plus review assertions for runtime-only expiry and incorrect scope. These are design tests, not runtime security evidence.

Nathan Kinnersley formally approved this internal architecture and contract baseline on 13 August 2026 in ADR-0018. The same decision accepts ADR-0017's database identity/context, tenant-local idempotency and release secret-scanning remediations for the internal development boundary. It does not claim independent assurance or production readiness.

### Stage 2B — bounded control-plane enrolment foundation (current; authorized with constraints)

Acceptance criteria:

- Only control-plane enrolment endpoints, tenant-scoped database entities/forward migrations and fictional-data device simulators are implemented; no real Windows Service or continuous endpoint runtime exists.
- Simulator private keys remain simulator-local; server receives only CSR/public material and each simulated device is independently revocable.
- Invitation redemption is atomic single-use within the approved TTL; 100 concurrent redemptions yield exactly one success and wrong provider/customer/site/capability yields none.
- Enrolment uses configured normalized HTTPS origins; simulators never receive credentials or routes for NATS, PostgreSQL or Redis.
- Development-only certificate behavior and two-tenant RLS/API isolation pass; no production certificate, CA/HSM, deployment or customer-use claim is made.
- Fresh/upgrade migrations, race/replay, audit, authorization, RLS, simulator and targeted security tests pass. A completed review and explicit approval are required before Stage 2C.

Security tests: stolen/replayed/expired/wrong-scope tokens, CSR/key substitution, impersonation, certificate rotate/revoke, local key extraction review, entitlement forgery, direct internal-service access, outage/storage-pressure tests.

### Stage 2C — read-only inventory and harmless communication proof (not authorized)

Acceptance criteria:

- Inventory is versioned, size bounded and untrusted; unsupported/fuzzed data cannot crash the agent/control plane or cross tenant.
- The only handler is side-effect-free `device.ping` version 1 with empty parameters; no shell, PowerShell, process, patch, support, tunnel, file-transfer or configuration operation exists.
- Agents reject all unknown, unsigned, modified, expired/future, replayed, wrong-tenant/device/capability/signer work before handler entry.
- Replay reservation and exact receipt survive restart; 10,000 redeliveries cannot invoke the handler twice, and mismatched substitution never returns the original result.
- Approved Windows 11 x64 install, upgrade, uninstall, least-privilege and recovery matrix passes.

Security tests: inventory fuzzing; signed-envelope canonicalization/interoperability; replay/reboot/clock boundaries; scope/entitlement substitution; receipt forgery; outage/reconnect expiry; proof of zero ping side effects.

## Stage 3 — Policy distribution and patch assessment (no install)

Deliver signed policy rollout/rollback and read-only Windows/approved third-party patch assessment.

Acceptance criteria:

- 100% policies are schema validated, versioned, signed, target bounded and auditable.
- Canary rollout halts on configured health threshold and automatically restores verified LKG within the approved recovery window.
- Assessment agrees with approved reference fixtures across the supported OS matrix; no installation path exists.
- Stale/offline devices expose policy/assessment age without silently applying expired policy.

Security tests: tamper/downgrade/wrong-tenant policy, malicious catalog metadata, failed rollout/rollback, expired signature, outage and disk corruption.

## Stage 4 — Typed low-risk remote jobs

Deliver a small reviewed allow-list of harmless diagnostic handlers; never generic shell/script execution.

Acceptance criteria:

- Every job has a schema, risk owner, permission, parameter bounds, timeout, output bound, rollback/compensation statement, and audit fields.
- Agents reject 100% of golden negative cases: unsigned, altered, expired, future, replayed, unsupported, wrong tenant/device/audience/key, or unauthorized locally.
- Durable replay protection survives service/device restart and NATS duplicate/redelivery tests.
- Target/throughput limits and cancellation semantics are demonstrated; every lifecycle transition is audited and receipt-linked.

Security tests: substitution/replay/reboot/clock skew, parser fuzzing, output exfiltration bounds, compromised technician, wildcard target, queue ACL bypass and signing-key rotation.

## Stage 5 — Controlled patch installation

Deliver policy-based staged Windows and approved third-party patch installation with maintenance windows and recovery.

Acceptance criteria:

- Package authenticity/source verification succeeds before install; untrusted/ambiguous packages fail closed.
- Canary/ring rollout, reboot policy, power/network interruption, failure threshold and rollback/recovery are demonstrated on the approved matrix.
- Success/failure/reboot and user-impact metrics reconcile with signed device receipts and audit events.
- Emergency stop prevents new dispatch within the approved bound; expired queued installs never execute.

Security tests: tampered package/catalog, downgrade, dependency confusion, interrupted install, reboot loop, compromised technician mass action, regional outage and duplicate delivery.

## Stage 6 — Remote-support integration

Integrate the approved product (MeshCentral only if evaluation passes); do not create an unrestricted platform shell.

Acceptance criteria:

- Tenant isolation, explicit consent/unattended policy, session expiry, recording/retention, technician indication, clipboard/file-transfer policy and audit are approved and enforced.
- Session credentials are one-time/short-lived and cannot be reused or exchanged across tenants/devices.
- Provider outage or compromise can be isolated/disabled without blocking core inventory.
- Independent penetration test has no unresolved critical/high findings.

Security tests: cross-tenant session, token replay, consent bypass, privilege escalation, recording tamper, provider webhook forgery, kill-switch exercise.

## Stage 7 — WireGuard endpoint tunnel

Deliver outbound-established, per-device WireGuard connectivity with explicit routes only; it grants no application authorization.

Acceptance criteria:

- Unique locally held device keys, approved IPAM/route/DNS design, rotation/revocation and overlap behavior are demonstrated at target scale.
- Cross-tenant and unintended internet/LAN routes are denied by automated reachability tests.
- Control-plane outage preserves approved LKG routing and rollback restores connectivity within the approved bound.
- MTU, roaming, captive portal, IPv6/leak, DNS failure and kill-switch behavior meet approved requirements.

Security tests: stolen key, route injection, overlap collision, DNS/IPv6 leak, replay/impersonation, revoked offline device, tunnel-controller regional failover.

## Stage 8 — Per-tenant OPNsense gateway management

Deliver isolated VM lifecycle and validated desired configuration through a private outbound control path.

Acceptance criteria:

- External scans find zero publicly reachable administrative interfaces; management requires approved private identity-aware access.
- Automated topology tests prove tenant network/credential/storage/log isolation.
- Config is validated, backed up, staged and health checked; a bad change rolls back within the approved recovery bound.
- Image/update provenance, backup restore, capacity, ownership and emergency access runbooks pass exercises.

Security tests: public exposure, cross-tenant reachability, compromised gateway containment, config injection, credential rotation, upgrade failure, restore and break-glass audit.

## Stage 9 — Cloud security policy and production readiness

Deliver governed DNS/firewall/web policy, two-UK-region operations, compliance evidence, and production release gates.

Acceptance criteria:

- Policy compiler produces deterministic reviewed output; conflict/shadow analysis and safe preview precede activation.
- Regional failure meets approved RTO/RPO with no unauthorized or duplicate job execution; failback is exercised.
- Restore tests meet data-integrity objectives; audit checkpoints independently detect modification/truncation.
- Load/SLO tests meet approved capacity with tenant fairness; on-call, incident response, vulnerability disclosure, privacy/retention and disaster recovery are exercised.
- Independent architecture review and penetration test have no unresolved critical/high findings; production approval is recorded.

Security tests: policy bypass/injection, DNS rebinding/evasion cases, gateway/control-plane split brain, region loss, database/audit tampering, certificate/root rotation, update/CI compromise and incident tabletop.

## Decision gates

Human approval items are tracked in [PRODUCT.md](PRODUCT.md) and ADR-0006. Approval must name owner, date, rationale, and constraints in an ADR before the dependent stage begins.

ADR-0009 ratified Stage 1 as an internal pre-production milestone. [ADR-0018](decisions/0018-stage2a-closeout-and-bounded-stage2b-authorization.md) formally approves Stage 2A and prospectively authorizes only the bounded Stage 2B control-plane, database and simulator scope. It does not authorize a real Windows Service, Stage 2C, customer preview, production certificates/data/deployment, patching, arbitrary commands, remote support, WireGuard or OPNsense control. Remaining human and production decisions are listed in [STAGE-2.md](STAGE-2.md), ADR-0006 and ADRs 0013–0018.
