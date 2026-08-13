# Test Strategy

## Principles

Security invariants are executable requirements. Tests must use hostile inputs, two or more tenants, deterministic time, and real PostgreSQL/NATS where their semantics matter. Mocks cannot prove RLS, ACL, transaction, replay, or delivery behavior.

## Test layers

- Static: formatting, schema validation, secret scanning, SAST, dependency policy, license checks, IaC/container scanning.
- Unit/property: authorization policy, state machines, parsers, canonicalization, expiry/skew boundaries, target selectors, rollback decisions.
- Contract: JSON Schema compatibility, golden signed envelopes, unsupported version/type rejection, size/fuzz cases.
- Integration: PostgreSQL RLS and pooling leakage, transactional outbox, NATS ACL/redelivery, certificate/revocation flows, idempotency.
- End-to-end: browser identity to audited intent; enrolment; inventory; staged policy; typed job lifecycle using a harmless test handler only when its stage is approved.
- Resilience: dependency loss, regional failover, clock skew, duplicate delivery, stale policy, storage pressure, backup restore.
- Supply chain: reproducible/pinned builds, SBOM, provenance/signature verification, compromised dependency/update simulations.
- Independent assurance: threat-model review, penetration test, and incident/recovery exercises before production.

## Mandatory security suites

Cross-tenant read/write/join/cache/queue/object/export denial; role and step-up bypass; stolen/expired/replayed enrolment; malicious endpoint payload/flooding; job replay/substitution/expiry/wrong-target/unknown-key; update rollback/freeze/signature compromise; gateway identity revocation and management exposure scan; SQL injection and compromised DB-role blast radius; CI token and dependency compromise; certificate rotation/revocation/offline behavior; regional outage and duplicate suppression; audit mutation/deletion/checkpoint verification.

## Evidence and gates

Each roadmap criterion maps to an automated result or reviewed exercise artifact. CI publishes test results, coverage trends, SBOM, scan reports, provenance, migration test evidence, and stage checklist. Flaky security tests block release until resolved. Production promotion requires no unresolved critical/high findings unless a named security owner records time-bounded acceptance.

## Stage 0 checks

`tools/check-stage0.ps1` verifies required paths, forbidden operational source extensions in protected scaffold areas, placeholder hygiene, required security phrases, and obvious secret patterns. It is a guardrail, not a full secret scanner or security review.

## Stage 1 checks

`tests/integration` creates a fresh PostgreSQL database, applies the real migration/seed, provisions unique least-privilege runtime logins/context capability and tests unauthenticated denial, authorized access, cross-tenant reads/writes, direct-login cross-role denial, runtime privilege attributes, forged-GUC and wrong-capability denial, route/header tampering, role escalation, order-independent membership removal, tenant-scoped and operation-bound canonical idempotency, capacity and concurrent substitution, effective audit scope, direct RLS and audit immutability. `AuthenticationConfigurationTests` proves development auth cannot start in Production. Portal gates are ESLint, strict TypeScript, Vitest and the Next.js production build.

The source scanner self-test uses temporary repositories to prove exact staged/index and release-`HEAD` blobs are scanned across additions, modifications, renames and deletions; a staged secret cannot be hidden by a clean working copy, and a dirty working-tree secret is checked separately. Isolated snapshots are passed to the digest-pinned Gitleaks default rules plus narrow NK extensions with full redaction, decoded-content scanning and nested-archive inspection. Tests cover environment/example templates, provider tokens, AWS credentials, Authorization headers, database URLs, archived credentials and encrypted PKCS#8/OpenSSH private-key headers, while ignored local `.env`, public certificates, public keys and approved placeholders pass. CI safety tests use isolated temporary directories/repositories to reject parent, root, sibling-prefix, traversal and junction output targets and to prove staged, unstaged, nonignored untracked and root-commit whitespace failures are detected while ignored generated/local files are excluded. Dependency audit evidence must show all solution projects plus NuGet transitive packages and a non-zero pnpm development/build dependency count. Exact commands are in [STAGE-1.md](STAGE-1.md).

## Stage 2A design checks

`tools/check-json-schemas.ps1` parses every schema and discovers `packages/contracts/fixtures/manifest.json`. It requires a single Boolean result from PowerShell's structural JSON Schema validator, rejects validator exceptions/unsupported output, inventories every declared format and applies explicit fail-closed assertions for canonical UUID, canonical whole-second UTC date-time and URI syntax. The enrolment-origin profile additionally parses and reconstructs a normalized HTTPS origin. Malformed JSON is rejected before schema validation. Expired and authenticated-scope/substitution fixtures deliberately remain structurally/format valid but runtime-invalid; the unsupported-local-capability fixture remains structurally valid but runtime-restricted. Their manifest entries name the runtime rule so reviews cannot mistake syntax validation for authorization.

Focused fixtures cover invitation metadata, CSR enrolment, result, capability declaration, active/revoked entitlement, heartbeat, `device.ping` envelope and receipt. Canaries cover invalid UUIDs, impossible/noncanonical timestamps, invalid ports, HTTP, credentials, path, query, fragment, malformed/lookalike hosts and other noncanonical origins. Unknown major/minor contracts and unknown properties fail closed through `const`/`additionalProperties`; capability identifiers are closed enums; the ping job is a `const` with an empty parameter object. Contract checks do not verify a cryptographic signature, CSR proof, token atomicity, authenticated scope, certificate state, time ordering/current-time, entitlement lookup/currentness, provider support or durable replay—those require Stage 2B/2C runtime tests.

Future Stage 2B security gates include 100-way atomic invitation redemption, two-tenant RLS/API matrices, CSR mutation/proof, local key non-exportability, certificate lifecycle/rotation/revocation, initial/heartbeat entitlement delivery, monotonic lineage/substitution, immediate server-side removal, next-contact revoked convergence, expired-offline fail-closed behavior, unsupported capability reporting and direct-NATS/data-tier reachability denial. Future Stage 2C gates add a current-entitlement/declaration recheck at issue and accept, JCS/signature interoperability, payload substitution, unknown signer, time/skew boundaries, durable replay across restart, exact-replay receipt behavior and proof that `device.ping` has no process/configuration/network/file side effects. Neither suite exists in Stage 2A.
