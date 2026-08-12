# Initial Data Model

Stage 1 implements the control-plane subset in `001_stage1_foundation.sql`. Future device, gateway, policy and job entities remain logical proposals. Retention, partitioning and higher-isolation tiers require review.

## Conventions

Customer-child tables include non-null `tenant_id`; primary/unique constraints include it where needed. The deliberate exception is the global idempotency-key primary key, whose row still carries a mandatory tenant and remains RLS-hidden so reuse in another tenant conflicts without disclosing the original result. The customer row's database UUID is the tenant root. Provider/platform/customer memberships are explicitly scoped records, so their non-applicable scope columns are null by constraint. Future foreign keys between customer-child tables must use `(tenant_id, id)` to prevent cross-tenant linkage. Stage 1 records use database-generated UTC timestamps; explicit concurrency/version fields are required when later stages add concurrent mutation workflows. Sensitive values are referenced by secret-manager identifiers, never stored as plaintext. PostgreSQL roles cannot bypass RLS in normal request/worker paths.

## Entities

| Entity | Key fields and relationships | Notes |
|---|---|---|
| `platforms` | database UUID, name, created UTC | Global root; one seeded locally |
| `service_providers` | database UUID, platform, name, slug | MSP scope; names/slugs are not boundaries |
| `customers` | database UUID, provider, name, slug | Customer ID is the tenant boundary |
| `user_identities` | database UUID, development external subject, state | No password storage; production requires a unique immutable issuer-plus-subject key before real OIDC identities |
| `memberships` | identity, platform/provider/customer scope, active/removal UTC | Server-side grants |
| `role_assignments` | membership, reviewed Stage 1 role key | Deny by default; production direction is explicit permissions/scopes bundled into roles |
| `sites` | `(tenant_id,id)`, name, time zone, created/updated UTC | Customer location/group; policy references are future work |
| `idempotency_records` | globally unique key, tenant, operation, actor subject, canonical request SHA-256, response resource, result code | One global key binding; RLS hides other-tenant records; first use, domain result and audit are atomic; mismatches fail with a sanitized audited conflict |
| `devices` | `(tenant_id,id)`, site, identity status, platform, last seen | Public identity reference only |
| `device_certificates` | tenant/device, serial, public key/fingerprint, validity, revoked_at/reason | No private keys |
| `enrolment_tokens` | tenant, hashed token ID, purpose/audience, expires_at, redeemed_at, installer binding | Atomic one-time redemption; never retain raw token |
| `gateways` | `(tenant_id,id)`, site, identity status, desired/observed revision | One OPNsense VM initially per tenant, model permits explicit evolution |
| `policies` | `(tenant_id,id)`, type, version, signed digest, state | Immutable published versions |
| `policy_assignments` | tenant, policy version, target selector, rollout plan | Validated bounded selectors |
| `device_policy_state` | tenant/device, desired/applied/LKG versions, health | Supports outage and rollback |
| `job_intents` | tenant/id, typed contract, actor, target selector, risk, approval state | Immutable after authorization |
| `job_instances` | tenant/id, intent, device, nonce, issued/expires, signer/key, payload digest, state | One target-bound execution envelope |
| `job_receipts` | tenant/job/device, status, timestamps, output digest/ref, agent signature | Output is bounded and separately classified |
| `approvals` | tenant, resource/version, approver, decision, time | Self-approval restrictions by policy |
| `inventory_snapshots` | tenant/device, collected_at, schema version, digest, object ref | Treat endpoint claims as untrusted |
| `patch_catalog_items` | global/provider identifiers, metadata version | No execution data |
| `patch_assessments` | tenant/device/item, applicability, evidence, time | Endpoint claim; policy evaluates later |
| `audit_events` | database UUID/time, tenant/provider/platform scope, actor, action, target, correlation, outcome, safe metadata, integrity hash | Insert-only writer; update/delete trigger; external checkpoints later |
| `outbox_messages` | tenant, aggregate/version, contract, payload, publish state | Transactional outbox |
| `revocations` | identity/key, reason, effective time, issuer | Rapid distribution plus bounded cert lifetime |

## State machines

- Enrolment: `issued -> redeemed | expired | revoked`; redemption is a compare-and-set transaction.
- Job intent: `draft -> pending_approval -> authorized -> cancelled`; authorization freezes content digest.
- Job instance: `created -> dispatched -> acknowledged -> running -> succeeded | failed | rejected | expired | cancelled`. Terminal states cannot return to executable states.
- Policy: `draft -> validated -> published -> superseded | revoked`; devices keep `last_known_good` separately.

## Isolation checks

RLS policies apply both `USING` and `WITH CHECK`. Tests use two tenants and verify reads, writes, joins, foreign keys, exports, queues, caches, object references, audit queries, and maintenance jobs. Connection pooling must reset tenant context and tests must detect context leakage.

## Retention and deletion

Not yet approved. Audit, support recordings, job output, inventory, network metadata, backups, and revoked identity records require separate schedules. Tenant deletion must be asynchronous, evidenced, backup-aware, and compatible with legal holds; it must never silently erase security audit obligations.
