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

`tests/integration` creates a fresh PostgreSQL database, applies the real migration/seed and tests unauthenticated denial, authorized access, cross-tenant reads/writes, route/header tampering, role escalation, order-independent membership removal, canonical site/removal idempotency including concurrent substitution, effective audit scope, direct RLS and audit immutability. `AuthenticationConfigurationTests` proves development auth cannot start in Production. Portal gates are ESLint, strict TypeScript, Vitest and the Next.js production build.

The source scanner self-test uses temporary repositories to prove exact staged/index and release-`HEAD` blobs are scanned across additions, modifications, renames and deletions; a staged secret cannot be hidden by a clean working copy, and a dirty working-tree secret is checked separately. It also proves environment/example templates and encrypted PKCS#8/OpenSSH private-key headers are rejected while ignored local `.env`, public certificates, public keys and approved placeholders pass. CI safety tests use isolated temporary directories/repositories to reject parent, root, sibling-prefix, traversal and junction output targets and to prove staged, unstaged, nonignored untracked and root-commit whitespace failures are detected while ignored generated/local files are excluded. Dependency audit evidence must show all solution projects plus NuGet transitive packages and a non-zero pnpm development/build dependency count. Exact commands are in [STAGE-1.md](STAGE-1.md).
