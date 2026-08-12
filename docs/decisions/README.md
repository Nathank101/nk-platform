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
| [0012](0012-atomic-idempotency-request-binding.md) | Accepted for Stage 1 close-out | Atomic global-key binding to tenant, operation, actor and canonical request |
