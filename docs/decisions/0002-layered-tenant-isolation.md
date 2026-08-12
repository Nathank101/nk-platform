# ADR-0002: Layered tenant isolation

- Status: Accepted for planning
- Date: 2026-08-10

## Context

UI filters and service checks alone are vulnerable to IDOR and implementation mistakes.

## Decision

Enforce tenant scope in authenticated API authorization and PostgreSQL RLS, with tenant-safe composite foreign keys. Extend isolation to NATS ACLs/subjects, cache/object namespaces, observability and operations. Use separate constrained roles for requests/workers; normal roles cannot bypass RLS.

## Consequences

Every access path needs two-tenant tests and pool-context reset. Some platform-wide operations need separately reviewed identities. Higher-isolation database tiers remain a future human decision.
