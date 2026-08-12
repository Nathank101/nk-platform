# Security Policy

## Reporting

Do not open a public issue for a suspected vulnerability. Nathan Kinnersley is the interim security owner during solo development. Until a private reporting address and disclosure SLA are approved, report directly through the organisation's approved private channel. Do not include customer data, credentials, or exploit automation. Customer preview is prohibited until the disclosure process is approved.

## Scope and status

All repository content is an internal pre-production Stage 1 foundation. Nothing here is approved for customer workloads, private preview, production deployment or real customer data. Supported-version and disclosure timelines will be defined before any external preview. An independent security review is mandatory before a customer preview; assigning product and security titles to the same solo developer is not separation of duties.

Critical findings may never be accepted for release. High findings require exceptional written acceptance by the named security owner, compensating controls, a remediation owner, expiry within 30 days and mandatory retest. No customer release is permitted while a high finding exposes customer data, privileged access or tenant isolation.

## Non-negotiable controls

- Every customer is a tenant; tenant isolation is enforced at API authorization and database RLS, including worker paths.
- Human and workload identities use least privilege. Privileged technician actions require phishing-resistant MFA and step-up authorization where risk warrants it.
- Production human identities use immutable OIDC issuer-plus-subject identifiers, never email alone. The portal uses a backend-for-frontend session boundary with Secure, HttpOnly and appropriate SameSite cookies; upstream tokens remain server-side and refresh tokens support rotation and revocation.
- Authorization is evaluated as explicit permissions and scopes bundled into reviewed roles. Platform administration remains separate from MSP and customer administration; uncontrolled Stage 1 custom roles are prohibited.
- Break-glass access uses dormant IdP-managed emergency identities, hardware-backed MFA, alerting and complete audit. Local application emergency passwords are prohibited.
- Endpoint and gateway identities are unique and independently revocable. Device private keys never leave the device.
- Enrolment tokens are single-use, audience-bound, tenant-bound, installer/purpose-bound where practical, and expire within a human-approved short window.
- Jobs are typed, schema-versioned, scoped, signed, expiring, replay-resistant, policy-authorized, and fully audited. Generic browser-to-shell execution is forbidden.
- Agents retain a verified last-known-good policy when disconnected and reject policy rollback unless explicitly authorized by a signed recovery procedure.
- Dangerous changes and agent updates use staged rollout, health gates, and rollback.
- Secrets live in an approved secret manager; source control contains placeholders only.
- Control connections originate outbound from endpoints/gateways. OPNsense management is reachable only through an authenticated private administrative path.

## Baseline practices

Threat modelling, dependency pinning, provenance/SBOM generation, signed builds, isolated CI identities, branch protection, peer review, secret scanning, SAST, dependency and container scanning, and auditable production changes are release prerequisites. Cryptographic algorithms and key custody require a dedicated review; do not invent custom cryptography.

Stage 1 development authentication is permitted only on loopback under the Development environment. It carries an external subject but no roles; PostgreSQL memberships remain authoritative. Production OIDC and BFF sessions are not yet implemented. Production configuration requires issuer/audience validation and separate database logins for ordinary, platform and audit-writer roles.

## Data handling

Stage 1 may use only fictional, purpose-bound development data. Collect only data necessary for contracted management functions. Classify inventory, user/device association, network metadata, technician activity, and security telemetry before Stage 2. UK-only storage and processing is the default; international subprocessors require explicit approval. Define retention, deletion, subject-access, backup, restore, legal-hold and immutable-audit policies before production data is accepted.
