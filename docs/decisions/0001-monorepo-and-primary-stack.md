# ADR-0001: Monorepo and primary stack

- Status: Accepted for planning
- Date: 2026-08-10

## Context

Portal, control-plane, agent, contracts, infrastructure and tests must evolve together without implying a single deployment or trust level.

## Decision

Use a monorepo. Future agent is a C#/.NET Windows Service; backend is ASP.NET Core; portal is Next.js; PostgreSQL is authoritative; NATS is initial jobs/events; Redis is optional and non-authoritative. Pin supported LTS versions in Stage 1 after approval.

## Consequences

Atomic contract changes and shared governance are easier. CI permissions and releases must remain component-scoped; monorepo access is not production access. Redis failure must not authorize actions or lose durable state.
