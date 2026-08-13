# ADR-0018: Stage 2A close-out and bounded Stage 2B authorization

- Status: Accepted for Stage 2A close-out and bounded Stage 2B development
- Decision date: 2026-08-13
- Product owner: Nathan Kinnersley
- Interim security owner: Nathan Kinnersley
- Milestone approver: Nathan Kinnersley

## Context

Stage 2A produced the device-trust architecture, threat model, proposed data model, versioned contracts, negative and positive fixtures, component-governance record and acceptance evidence. Pre-Stage-2B hardening also remediated the Stage 1 security-scan findings covering separate runtime database identities and protected request context, tenant-local operation-bound idempotency, and maintained release/source secret scanning.

This decision records formal approval on 13 August 2026. It does not backdate approval, rewrite any earlier ADR, claim independent assurance, approve customer use or represent the design as production-ready. Nathan Kinnersley currently holds the product-owner, interim-security-owner and milestone-approver roles. That is explicitly not separation of duties.

## Decision

Stage 2A is approved as NK Platform's internal development architecture and contract baseline. The database-identity/context, tenant-local idempotency and release secret-scanning remediations recorded by ADR-0017 are accepted for the same internal development boundary.

Stage 2B is authorized only for:

- control-plane enrolment implementation;
- tenant-scoped database entities and forward-only migrations needed by that enrolment boundary; and
- device simulators using fictional, purpose-bound development data.

Development-only certificate material or an isolated test adapter may be used only where necessary to exercise simulator enrolment. It must be unmistakably non-production, contain no production key material and confer no production certificate or CA claim.

This authorization does not include a real Windows Service, Stage 2C, production certificates, customer data, customer preview or production deployment. It does not include patch assessment or execution, arbitrary commands, shell or PowerShell dispatch, remote support, WireGuard tunnelling, OPNsense control, NATS job processing, inventory collection or any other RMM execution path.

Stage 2B must complete its own measurable positive, negative, cross-tenant, replay/race, authorization, RLS, audit, migration and simulator tests. Its implementation and evidence require a completed review and a new explicit human approval before Stage 2C begins. Stage 2B completion does not automatically authorize Stage 2C.

## Security and governance implications

The lack of independent separation of duties is accepted only for this internal fictional-data development milestone. A later independent security assessment remains mandatory before customer preview and cannot be replaced by this approval or by the approver holding multiple roles.

The following remain production blockers:

- production OIDC and the BFF session boundary with immutable issuer-plus-subject human identities;
- approved secrets management and workload-credential lifecycle;
- production CA/HSM and release-signing key custody;
- immutable application base images and signed build provenance;
- approved UK hosting and tested two-region recovery;
- approved data, idempotency, certificate and audit retention/deletion policies;
- independently controlled audit WORM storage or integrity checkpointing; and
- independent architecture, security and penetration testing.

Complete control-API process compromise remains capable of using the protected request-context capability. Migration-identity compromise and PostgreSQL-superuser compromise remain trusted-boundary risks. This approval does not claim to contain those compromises.

## Consequences

Stage 2A documents and contracts may be treated as the reviewed internal baseline for bounded Stage 2B work. Stage 2B implementation must stay behind the control-plane HTTPS boundary, derive tenant/device scope server-side, preserve append-only auditing, use only fictional development data and keep simulator private keys outside the control plane.

Any real endpoint service, continuous device runtime, production cryptographic custody, customer-facing use or later operational capability requires a separate decision. If bounded Stage 2B work reveals a material trust-boundary or contract change, the affected ADRs and threat model must be updated before implementation continues.

## Relationship to earlier decisions

This ADR closes the Stage 2A human-approval item without modifying ADRs 0013–0017. It prospectively authorizes the bounded Stage 2B scope above. It does not supersede ADR-0009's production deferrals, ADR-0017's residual risks, or any production gate in ADR-0006.
