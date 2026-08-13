# Architecture Decision Records

ADRs are immutable decision history. Use `NNNN-short-title.md` with status, context, decision, consequences, security implications, and supersession links. Changing a decision adds a new ADR rather than rewriting accepted history.

| ADR | Status | Decision |
|---|---|---|
| [0001](0001-monorepo-and-primary-stack.md) | Accepted for planning | Monorepo and primary technology stack |
| [0002](0002-layered-tenant-isolation.md) | Accepted for planning | Layered tenant isolation with PostgreSQL RLS |
| [0003](0003-device-identity-and-enrolment.md) | Proposed | Device identity and enrolment principles |
| [0004](0004-typed-signed-job-envelope.md) | Proposed | Typed signed job envelope; no generic shell |
| [0005](0005-outbound-control-and-tenant-gateways.md) | Accepted for planning | Outbound control and isolated gateways |
| [0006](0006-human-decision-gates.md) | Open | Decisions requiring human approval |
| [0007](0007-stage1-control-plane-security-baseline.md) | Accepted for Stage 1 development | Identity, RLS and audit implementation baseline |
| [0008](0008-local-compose-network-and-loopback-publication.md) | Accepted for Stage 1 development | Docker 29-compatible local bridge with loopback-only publication |
| [0009](0009-stage1-governance-and-ci-closeout.md) | Accepted for Stage 1 close-out | Internal-only milestone governance, deferrals and provider-neutral evidence boundary |
| [0010](0010-fail-closed-required-auditing.md) | Accepted for Stage 1 close-out | Fail-closed audit-before-response model for classified protected operations |
| [0011](0011-explicit-portal-origin-allowlist.md) | Accepted for Stage 1 close-out | Explicit exact external-origin validation for browser mutations |
| [0012](0012-atomic-idempotency-request-binding.md) | Superseded in part by ADR-0017 | Original atomic global-key binding and canonical request design |
| [0013](0013-stage2a-device-identity-and-enrolment.md) | Accepted for Stage 2A design | Local device keys, CSR proof, single-use scoped invitations and fail-closed lifecycle |
| [0014](0014-modular-capabilities-and-provider-adapters.md) | Accepted for Stage 2A design | One base agent, server entitlements and replaceable capability providers |
| [0015](0015-signed-device-ping-and-replay-boundary.md) | Accepted for Stage 2A contract design | Canonical signed `device.ping`, receipts and durable replay boundary |
| [0016](0016-reuse-first-component-governance.md) | Accepted for Stage 2A design | Licence-aware reuse registry and component approval gates |
| [0017](0017-stage1-security-scan-remediation.md) | Accepted for pre-production security remediation | Separate database logins, tenant-scoped idempotency and maintained secret scanning |
| [0018](0018-stage2a-closeout-and-bounded-stage2b-authorization.md) | Accepted for Stage 2A close-out and bounded Stage 2B development | Formal Stage 2A approval, internal security-hardening acceptance and constrained simulator/control-plane Stage 2B authorization |
