# ADR-0007: Stage 1 control-plane security baseline

- Status: Accepted for Stage 1 development
- Date: 2026-08-10

## Context

Stage 1 requires a usable management API and portal while production identity, hosting, recovery and audit-retention providers remain unapproved. Tenant isolation must be testable independently of UI behavior.

## Decision

Pin .NET SDK 10.0.302, Node.js 24, Next.js 16 and pnpm 11 for Stage 1. Use generic OIDC bearer validation in production configuration and a separate header/cookie development identity mechanism that hard-fails outside Development. Model platform, service provider, customer tenant, site, identity, membership, role assignment and audit event. Use PostgreSQL database-generated UUIDs and UTC timestamps.

Ordinary, platform-wide and audit-write database paths assume separate `NOBYPASSRLS` roles. Every request sets transaction-local subject and scope context. Customer/provider access is proven by server-side membership functions and forced RLS. Platform-wide reads require both a platform-administrator membership and the explicit platform database role. Audit events use a dedicated append-only function path, immutable triggers and a content integrity hash; callers receive no direct table insert/update/delete permission. Data mutations append domain audit events atomically through a `SECURITY DEFINER` function that rejects actor, scope or correlation values inconsistent with the transaction context; request middleware separately records HTTP outcomes.

## Security implications

Development auth accepts only an external-subject selector and never roles; it is loopback-only and impossible to start under Production. Local development uses the bootstrap PostgreSQL credential and immediately assumes constrained roles; production must use distinct login credentials so ordinary runtime access cannot assume platform or audit roles. As refined by ADR-0010, denied cross-tenant HTTP attempts are recorded with an explicit unestablished effective scope rather than injected into the target tenant's audit stream.

## Consequences

No custom production password store is introduced. Production IdP, session management, separate database login provisioning, WORM audit checkpoints, retention, UK regions and RPO/RTO remain approval gates. No Stage 2 endpoint behavior is authorized.

## Supersession

This ADR extends ADR-0001 and ADR-0002. A production identity/database deployment ADR must supersede the local bootstrap aspects before external release.
