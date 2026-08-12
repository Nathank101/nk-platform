# ADR-0010: Fail-closed required auditing

- Status: Accepted for Stage 1 close-out
- Date: 2026-08-11

## Context

ADR-0007 introduced append-only PostgreSQL audit events and atomic domain events for mutations, but its HTTP middleware wrote outcome events after the protected response. A database failure or request cancellation could therefore allow protected content to be returned without the mandatory audit event.

## Decision

Every Stage 1 control-plane endpoint has explicit security-audit metadata. Protected read results and non-success mutation results are wrapped before ASP.NET Core executes the `IResult`. The wrapper durably appends one bounded audit event and only then executes the protected result. If persistence fails or reaches its bounded server-side timeout, the protected result is discarded and a sanitized `503` Problem Details response containing the correlation ID is executed instead.

The mandatory audit write uses a server-controlled timeout rather than the request-abort token. Client cancellation therefore cannot cancel the audit transaction and turn a missing event into a successful response. Health endpoints are not classified and do not depend on audit storage.

Effective audit scope is stored in a server-only request context after authorization establishes a provider/customer membership or platform-administrator path. Route, query, body and header identifiers never establish that context. An authenticated own-tenant denial retains its confirmed tenant; a cross-tenant or missing-context request is labelled `unestablished`; platform-administrator activity is labelled `platform` rather than being inferred as tenant activity. A sanitized route resource UUID may remain the requested resource without becoming the effective tenant.

Successful mutations continue to append exactly one domain audit event in the same transaction as the state change. Idempotent replays and successful no-op removals also append one request-correlated domain event, allowing the result wrapper to skip a duplicate HTTP event. The outer middleware remains a best-effort fallback only for authentication/authorization or handled-error paths that return no protected content before the endpoint filter executes.

## Security implications

Protected response bytes and headers are not started before the required audit commit. Audit failures are logged internally with the correlation ID, while clients receive no database exception detail. Append-only functions, immutable triggers, RLS context checking and bounded metadata remain unchanged.

Denied cross-tenant results remain explicitly unestablished-scope evidence: their requested resource identifier is retained, but the event is not inserted into the target tenant's audit stream. Authenticated denials inside a server-confirmed membership scope remain attributable to that tenant, preserving useful security evidence without trusting attacker-selected scope.

## Consequences and limitations

Stage 1 protected endpoints must return `IResult` and carry explicit audit metadata. The implementation safely defers small JSON results in memory; streaming, file-transfer and unbounded response types are not authorized by this decision and require a separate durable audit design before use. An audit-store outage makes classified protected reads unavailable by design.

The server-controlled five-second persistence bound is a Stage 1 local baseline, not an approved production SLO. Authentication failures may still be audited after their non-sensitive denial response because authorization middleware can short-circuit before the endpoint filter. Production immutable/WORM export, retention and regional availability remain unresolved governance decisions.

## Supersession

This ADR supersedes ADR-0007 only for HTTP outcome-audit timing and failure behavior. ADR-0007 remains authoritative for identity, RLS, append-only storage and transactional mutation auditing.
