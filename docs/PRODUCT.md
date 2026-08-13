# Product Definition

## Purpose

NK Platform will give an MSP a tenant-separated control plane for endpoint inventory, patch policy, typed remote-management jobs, remote-support integration, secure endpoint connectivity, and centrally governed customer gateways and cloud security policy.

## Actors

- MSP platform administrators manage the MSP organisation and high-risk platform settings.
- Technicians operate only on assigned tenants and permissions.
- Customer approvers may approve high-risk actions for their tenant.
- Endpoints and gateways authenticate as unique non-human principals.
- Security/audit reviewers inspect activity without operational powers.
- Platform services act through narrowly scoped workload identities.

## Implemented Stage 1 scope

Stage 0 defined boundaries, contracts and gates. Stage 1 implements the human identity abstraction, platform/MSP/customer/site hierarchy, membership roles, tenant-aware management API, portal and append-only audit foundation. It deliberately delivers no endpoint, RMM or network control.

Stage 1 is an internal pre-production foundation only. It authorizes no customer use, private preview, production deployment or real customer data. Nathan Kinnersley is the interim product owner, interim security owner and Stage 1 approver during solo development; this is not separation of duties. ADR-0009 requires an independent security review before any customer preview.

## Current Stage 2A scope

Stage 2A defines device identity, single-use enrolment, lifecycle states, server-authorized entitlements, modular provider boundaries, outbound device communications and the one harmless future proof job `device.ping`. It consists only of documentation, proposed data/API models, JSON Schemas, fixtures and validation tests. It adds no agent, endpoint, migration, CA, signing key, job dispatcher or handler.

The first implementation target, if Stage 2B is separately approved, is Windows 11 x64. The design keeps Windows Server, Windows on ARM and later macOS/Linux adapters replaceable. Customers may select commercial bundles called Firewall, Patching, RMM, Remote Support or Everything, but those bundle names are billing inputs: the server expands them into explicit capability entitlements, and neither a portal field nor an agent declaration grants authority.

## Intended capabilities (later stages)

Tenant and access management; Windows inventory; policy-driven patch assessment and later installation; a closed catalogue of remote jobs; third-party remote-support integration; WireGuard connectivity; isolated per-tenant OPNsense gateways; and cloud DNS/firewall/web policy delivery.

## Explicit non-goals

- Building antivirus, EDR, a general-purpose scripting platform, or a covert/unattended access mechanism.
- Public exposure of OPNsense administration.
- Shared gateway administrative planes without tenant isolation.
- Treating UI filtering as a security boundary.
- Assuming WireGuard alone provides application authorization or tenant isolation.

## Product principles

Safety beats convenience for privileged operations. Access is deny-by-default; every mutation is attributable; agents remain safe when offline; changes are reversible; and tenant compromise should not become platform or cross-tenant compromise.

## Success measures

Stage-level measures are in [ROADMAP.md](ROADMAP.md). Product-wide measures before general availability include zero known cross-tenant paths, 100% privileged mutations audited, recovery objectives demonstrated across two UK regions, and signed provenance for every deployable artifact.

## Approval status

ADR-0009 approves the internal Stage 1 ownership, risk-acceptance policy, OIDC identifier rule, BFF boundary, MFA/step-up principles, permission-oriented authorization direction, break-glass principles, Stage 1 toolchain and fictional-data-only boundary.

Before production provisioning, real customer data or customer preview, whichever comes first, humans must still approve the production IdP and federation model; session timeouts; UK cloud and regional topology; RPO/RTO; secret manager and database identities; audit WORM and retention; registry and signing custody; and commercial licensing, support and disclosure policy. Later-stage decisions remain open: cryptographic profile, enrolment lifetime, supported Windows builds, dangerous-job approval, patch providers, remote support, OPNsense operations, WireGuard networking and regulated-market scope.
