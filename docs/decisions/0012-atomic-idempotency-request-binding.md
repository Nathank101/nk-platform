# ADR-0012: Atomic idempotency request binding

- Status: Accepted for Stage 1 close-out
- Date: 2026-08-11

## Context

The Stage 1 site-create endpoint previously looked up an idempotency key and returned its stored resource without proving that a retry represented the same request. Membership removal later accepted a key without binding it at all. Either path could allow operation, actor, tenant or payload/target substitution, and concurrent first-use requests needed deterministic serialization before checking or creating a binding.

## Decision

One raw idempotency key has exactly one binding across the Stage 1 control plane. The binding stores the server-authorized customer, operation, authenticated subject, lowercase SHA-256 canonical-request digest, response resource and stable result classification. This global key namespace makes tenant, actor and operation substitution a conflict; a cross-tenant collision returns only generic `409` Problem Details and cannot read the other tenant's RLS-hidden binding or result. Callers must therefore generate high-entropy operation-unique keys.

The transaction first acquires a PostgreSQL transaction-scoped advisory lock derived from SHA-256 of a domain-separated, length-delimited key. It then reads any binding visible in the authorized tenant. Matching scope, operation, actor and digest return the original result; a mismatch or RLS-hidden global collision appends one denied conflict audit event and returns `409`. Audit resource identifiers retain their actual domain type: membership operations identify the requested membership, while an identifier from a different operation is never relabelled as a site. A first use claims the binding before changing domain state, then commits the binding, domain change and success/no-op audit together. The key and raw request content are not written to logs or audit metadata.

The versioned `site.create.v1` canonical representation is fixed-order UTF-8 JSON. Name and time zone are trimmed and Unicode-normalized to NFC; blank time zones become `Europe/London`; validation applies to the canonical values. The versioned `membership.remove.v1` representation is fixed-order UTF-8 JSON containing its contract, membership UUID and the server-resolved immutable user-identity UUID (or JSON `null` when the target does not exist). A first removal of an active target records `membership.removed`; an absent or already-inactive target records `membership.remove.noop`. An authorized exact replay returns `204` without another removal and records `membership.remove.replayed` with the original sanitized result classification.

Migration `004_idempotency_request_binding.sql` adds the actor and digest columns forward-only. Pre-existing development bindings receive an intentionally non-matching legacy marker, so their reuse fails closed rather than claiming an unprovable match.
Migration `005_generalized_idempotency_binding.sql` adds the result classification and changes the primary key to the global idempotency-key namespace. It deliberately fails rather than silently merge pre-existing duplicate keys across tenant/operation scopes.

## Security implications

Tenant scope remains enforced by service authorization and RLS. Equal key text in different customers cannot disclose or reuse another customer's result, but it does conflict as required by the global binding. Guessing a valid high-entropy key yields only a generic collision signal; low-entropy caller keys would create avoidable denial-of-service and existence-oracle risk and are prohibited operationally. Actor, operation, tenant and payload/target substitution produce a sanitized, correlated conflict. The database unique constraint remains the final integrity backstop even if the 64-bit advisory-lock projection collides; such a collision can serialize unrelated requests but cannot merge their bindings.

## Consequences and limitations

Changing canonicalization or semantic defaults requires a new canonical contract version and compatibility plan. Authorization is re-evaluated before a replay, so a caller that has lost access cannot use an old key to recover the result. Stage 1 retains bindings indefinitely because retention is a human decision; bounded expiry/partitioning must not be introduced silently. The global-key collision signal and indefinite table growth require explicit production review. This design covers site creation and membership removal only and must be applied deliberately to each later mutation contract.

## Supersession

This refines the general mutation/idempotency direction in ADR-0007 without changing its identity, authorization, RLS or audit decisions.
