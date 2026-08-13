# Initial Data Model

Stage 1 implements the control-plane subset in `001_stage1_foundation.sql`. Stage 2A refines device, invitation, capability and replay entities as logical proposals only: there is no Stage 2 migration. Gateway, policy and operational job entities remain future proposals. Retention, partitioning and higher-isolation tiers require review.

## Conventions

Customer-child tables include non-null `tenant_id`; primary/unique constraints include it where needed. Idempotency bindings are keyed by authorized tenant and caller key; operation, actor and canonical request digest remain mandatory binding fields. The customer row's database UUID is the tenant root. Provider/platform/customer memberships are explicitly scoped records, so their non-applicable scope columns are null by constraint. Future foreign keys between customer-child tables must use `(tenant_id, id)` to prevent cross-tenant linkage. Stage 1 records use database-generated UTC timestamps; explicit concurrency/version fields are required when later stages add concurrent mutation workflows. Sensitive values are referenced by secret-manager identifiers, never stored as plaintext. PostgreSQL runtime logins cannot bypass RLS and have exactly one group-role membership, while the migration credential is absent from the running API.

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
| `idempotency_records` | `(tenant_id,key)`, operation, actor subject, canonical request SHA-256, response resource, result code, created UTC | Tenant-local binding; first use, domain result and audit are atomic; operation/actor/request mismatches fail with a sanitized audited conflict; new keys are 32–128 characters; preserved 8–31-character Stage 1 rows permit only fully bound exact replay; an atomic configurable per-tenant ceiling bounds growth |
| `request_context_credentials` | singleton capability digest | Migration-owned; no runtime-role table access; digest only, never the bearer capability |
| `request_contexts` | backend PID, transaction ID, subject, tenant/provider, correlation | Security-definer-managed context used by RLS; caller-settable custom GUCs have no authority; stale transaction IDs do not match |
| `devices` (proposed) | `(tenant_id,id)`, provider, site, lifecycle status, platform/architecture, created/state-changed/last-seen UTC, current entitlement revision | Human identity fields are prohibited; metadata is untrusted until server-established scope is applied |
| `device_certificates` (proposed) | `(tenant_id,id)`, device, issuer/profile reference, serial, SPKI SHA-256, validity, issued/revoked UTC and reason | Certificate/public fingerprint only; never private keys; serial/profile uniqueness scoped to issuer |
| `enrolment_invitations` (proposed) | `(tenant_id,id)`, provider, site, token hash/profile, audience, permitted capabilities, expires/redeemed/revoked UTC, created-by human identity | Raw random token returned once and never stored; hash globally unique; atomic one-use redemption creates device/certificate/audit |
| `device_capability_declarations` (proposed) | `(tenant_id,device_id,declaration_id)`, agent/platform/architecture/provider versions, declared capability IDs, collected UTC, digest | Endpoint evidence only; never grants authority; immutable per declaration |
| `device_entitlements` (proposed) | `(tenant_id,device_id,revision)`, authoritative subscription reference, explicit module/capability IDs, issued/expires UTC, state and signer reference | Immutable revision; `everything` expanded before storage; active/LKG selection is server policy |
| `device_replay_reservations` (proposed) | `(tenant_id,device_id,job_instance_id)`, nonce, envelope digest, reserved UTC, terminal receipt reference | Unique tenant/device/nonce and job binding; durable before handler dispatch; exact replay returns original receipt |
| `gateways` | `(tenant_id,id)`, site, identity status, desired/observed revision | One OPNsense VM initially per tenant, model permits explicit evolution |
| `policies` | `(tenant_id,id)`, type, version, signed digest, state | Immutable published versions |
| `policy_assignments` | tenant, policy version, target selector, rollout plan | Validated bounded selectors |
| `device_policy_state` | tenant/device, desired/applied/LKG versions, health | Supports outage and rollback |
| `job_intents` | tenant/id, typed contract, actor, target selector, risk, approval state | Immutable after authorization |
| `job_instances` | `(tenant_id,id)`, intent, device, capability, nonce, issued/not-before/expires, signer/key, payload/envelope digests, state | One target-bound execution envelope; Stage 2 design permits only `device.ping` |
| `job_receipts` | `(tenant_id,id)`, job/device, status, device timestamp, received UTC, envelope digest, reason, certificate/key and signature | Stage 2 receipt has no free-form output; later output is separately classified |
| `approvals` | tenant, resource/version, approver, decision, time | Self-approval restrictions by policy |
| `inventory_snapshots` | tenant/device, collected_at, schema version, digest, object ref | Treat endpoint claims as untrusted |
| `patch_catalog_items` | global/provider identifiers, metadata version | No execution data |
| `patch_assessments` | tenant/device/item, applicability, evidence, time | Endpoint claim; policy evaluates later |
| `audit_events` | database UUID/time, tenant/provider/platform scope, actor, action, target, correlation, outcome, safe metadata, integrity hash | Insert-only writer; update/delete trigger; external checkpoints later |
| `outbox_messages` | tenant, aggregate/version, contract, payload, publish state | Transactional outbox |
| `revocations` | identity/key, reason, effective time, issuer | Rapid distribution plus bounded cert lifetime |

## State machines

- Enrolment invitation: `issued -> redeemed | expired | revoked`; redemption is a compare-and-set/row-lock transaction and every terminal state is irreversible.
- Device identity: initial `active`; human/service transitions may produce `suspended`, `revoked` or `retired`. Only `active` can use device APIs. Reactivation, if any, requires a future decision; `revoked` and `retired` are terminal in Stage 2A.
- Entitlement revision: `issued -> active -> superseded | expired | revoked`; one active/LKG revision per device, and a declaration never changes it.
- Job intent: `draft -> pending_approval -> authorized -> cancelled`; authorization freezes content digest.
- Job instance: `created -> dispatched -> acknowledged -> running -> succeeded | failed | rejected | expired | cancelled`. Terminal states cannot return to executable states.
- Policy: `draft -> validated -> published -> superseded | revoked`; devices keep `last_known_good` separately.

## Isolation checks

RLS policies apply both `USING` and `WITH CHECK`. Tests use two tenants and verify reads, writes, joins, foreign keys, exports, queues, caches, object references, audit queries, and maintenance jobs. Connection pooling must reset tenant context and tests must detect context leakage.

For proposed Stage 2 tables, every reference from certificate, declaration, entitlement, replay reservation, job or receipt to a device uses `(tenant_id, device_id)`. Provider/customer/site consistency is enforced server-side and by composite database keys. Public enrolment exchange starts without tenant context, so a narrowly privileged stored operation must look up the token hash and atomically establish exactly one invitation scope without returning cross-tenant existence details; the ordinary application role must not gain a tenant-bypass read path.

## Retention and deletion

Not yet approved. Idempotency bindings, including preserved short Stage 1 rows, are retained indefinitely because there is no automatic deletion schedule or approved cleanup authority; reaching the configured per-tenant ceiling fails closed until approved maintenance releases capacity. Invitation hashes, certificate history/revocation, device metadata, declarations, entitlements, replay reservations/receipts, audit, support recordings, job output, inventory, network metadata and backups require separate schedules. Replay retention must be at least the maximum accepted job lifetime plus approved clock/offline margin, but no duration is selected. Tenant deletion must be asynchronous, evidenced, backup-aware, and compatible with legal holds; it must never silently erase security audit obligations.
