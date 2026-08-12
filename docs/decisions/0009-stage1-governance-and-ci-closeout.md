# ADR-0009: Stage 1 governance and CI close-out

- Status: Accepted for Stage 1 close-out
- Decision date: 2026-08-11
- Interim product owner: Nathan Kinnersley
- Interim security owner: Nathan Kinnersley
- Stage 1 approver: Nathan Kinnersley

## Context

Stage 1 implementation and technical verification began before the approvals required by ADR-0006 were recorded. The implementation is an internal pre-production identity, tenancy and audit foundation. It is not a customer release, private preview, production deployment, or authorization to process real customer data. Solo development means product approval, security approval and implementation are not presently separated.

This ADR records a prospective decision only. It does not backdate approval, conceal the process deviation, rewrite existing ADR history, claim independent assurance, or authorize Stage 2.

## Decision

Nathan Kinnersley is the interim product owner, interim security owner and final Stage 1 approver during solo development. An independent security review is mandatory before any customer preview. The pre-ADR-0006 implementation is prospectively ratified for Stage 1 close-out subject to the repository checks and evidence described below.

The following governance decisions are approved for the internal Stage 1 milestone:

- Critical security findings may never be accepted for release.
- A high finding may be accepted only exceptionally by the named security owner. Acceptance requires a written rationale, compensating controls, a named remediation owner, expiry within 30 days and mandatory retest. Customer release is prohibited while the finding exposes customer data, privileged access or tenant isolation.
- Production human identity uses standards-compliant OIDC and immutable issuer-plus-subject identifiers, never email alone.
- The portal production session boundary is a backend for frontend. Secure, HttpOnly and appropriate SameSite cookies hold only the portal session; upstream access and refresh tokens remain server-side. Refresh tokens require rotation and revocation.
- Privileged platform and MSP identities require phishing-resistant MFA. Security-sensitive operations require API-validated recent step-up authentication. Exact timeout values remain configurable and are not approved for production.
- Authorization uses explicit permissions and scopes bundled into reviewed roles. Platform administration remains separate from MSP and customer administration. Stage 1 does not introduce uncontrolled custom roles.
- The future break-glass model uses dormant IdP-managed emergency identities, hardware-backed MFA, alerting and complete audit. Local application emergency passwords are prohibited.
- The Stage 1 toolchain pins in ADR-0007 are approved with controlled security patching, scheduled upgrade review and an emergency vulnerability-update process.
- Stage 1 uses only fictional, purpose-bound development data. Real customer data is prohibited.
- Provider-neutral verification may produce deterministic manifests, unsigned SBOMs and evidence packages. These outputs are not signed provenance and are not production release artifacts.

The current portal does not implement production OIDC or the production BFF session lifecycle. It implements only a development-only HttpOnly subject cookie and server-to-server development header. No upstream token is stored in or exposed to browser JavaScript. The current database also keys development identities by subject alone; an issuer-plus-subject migration is mandatory before real OIDC identities. Production authentication remains a gated implementation, not a completed Stage 1 capability.

The current authorization implementation uses reviewed fixed role keys in C# and PostgreSQL. Converting it to the approved permission model requires an additive schema migration, permission-resolution functions, RLS helper changes and endpoint policy changes. The verified role baseline remains internal-only and must not be represented as the final production authorization model.

## Explicit deferrals

Every deferral below expires before production provisioning, processing real customer data or customer preview, whichever occurs first. The more specific trigger also applies. Nathan Kinnersley owns each deferral in the stated interim role until a successor is recorded.

| Deferred decision | Interim owner | Additional trigger or constraint |
|---|---|---|
| Production IdP vendor and customer identity federation | Product and security owner | Before enabling production OIDC or inviting an external identity |
| Exact idle, absolute and step-up session timeouts | Security owner | Before enabling production sessions |
| Cloud provider and two-UK-region topology | Product and security owner | Before creating any production cloud resource |
| Active/passive versus active/active topology and final RPO/RTO | Product and security owner | Before production data-store or recovery architecture is provisioned |
| Production secret manager and database credentials | Security owner | Before provisioning a non-development workload identity or database login |
| Audit WORM provider and retention duration | Product and security owner | Before retaining real security or customer audit data |
| Artifact registry | Product owner | Before publishing or distributing a deployable artifact |
| Production signing-key custody and signed attestation mechanism | Security owner | Before publishing or deploying a release artifact |
| Commercial licensing, support and vulnerability-disclosure policy | Product owner, with appropriate legal/security review | Before any customer preview, offer or support commitment |

While deferred, UK-only storage and processing is the default; international subprocessors require explicit approval; workload and database identities remain separate and least privilege; the runtime API never holds migration or bootstrap authority; and append-only database auditing is supplemented by independently controlled immutable checkpoints before customer data is accepted.

## CI and evidence boundary

The repository provides a provider-neutral PowerShell entry point for source checks, locked restores, builds, tests, dependency-audit reports, deterministic manifests, unsigned SBOMs and evidence packaging. A release-mode evidence run fails closed when the source tree is dirty. Hosted CI, workload identity, registry and signing configuration remain unselected.

The current Git origin is hosted on GitHub, so GitHub Actions with managed ephemeral runners is a candidate for later approval. This ADR does not select it and no provider-specific workflow or static CI credential is authorized.

## Consequences

Stage 1 can be reviewed as an internal pre-production milestone once its intended source is committed, independently reviewed as required, and the clean-tree verification evidence passes. Approval of Stage 1 does not approve customer use, production readiness, real data, Stage 2, or any endpoint, job, patch, tunnel, remote-support or gateway behavior.

The lack of present separation of duties is explicit residual risk. It cannot be cured by assigning multiple titles to the same individual; independent review is the required control before customer preview.

## Supersession

This ADR prospectively closes the Stage 1 human-decision portion of ADR-0006 for an internal milestone and constrains ADR-0007. It does not supersede the production approval gates in either ADR.
