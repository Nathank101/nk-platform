# Threat Model

## Method and assets

This living model uses trust-boundary/data-flow analysis with STRIDE-style prompts. Primary assets are tenant separation, device/gateway and human identities, signing keys, policy/job integrity, software updates, customer network traffic, credentials, inventory, audit evidence, and service availability.

Assume internet attackers, compromised technicians, hostile customer endpoints, compromised dependencies/CI, malicious insiders, and partial service/region compromise. Do not trust browser input, endpoint telemetry, gateway status, queue delivery uniqueness, or network location.

## Trust boundaries

See the diagram in [ARCHITECTURE.md](ARCHITECTURE.md). Boundaries include browser/API edge, external IdP, service/data tier, signing service, NATS, endpoint, per-tenant gateway/data plane, artifact pipeline, observability/audit store, secret manager, and UK regional boundary.

## Threats and required mitigations

| Threat | Example impact | Prevent/detect/recover controls | Required tests |
|---|---|---|---|
| Cross-tenant access | Read or mutate another customer | Server-derived tenant context, RBAC/ABAC, RLS `USING`/`WITH CHECK`, composite FKs, tenant-scoped queue/cache/object/log access | Two-tenant adversarial tests on every access path; pooling context-leak test |
| Compromised technician | Fleet-wide destructive action | Phishing-resistant MFA, least privilege, tenant assignment, step-up, approval/separation of duties, rate/target limits, rapid session revocation, audit alerts | Stolen-session and privilege-escalation exercises; mass-action limits |
| Stolen enrolment installer/token | Rogue device joins tenant | Short-lived one-time token, hashed storage, audience/tenant/purpose binding, local key generation, atomic redemption, throttling and alerts | Replay, race, expiry, wrong-tenant/audience and token-leak tests |
| Malicious endpoint | False telemetry, parser exploit, service abuse | Unique identity, distrust input, schemas/size/rate limits, least-privileged agent, isolation, no lateral credentials, anomaly detection | Fuzzing, oversized input, impersonation, flood and cross-device tests |
| Job replay/substitution | Repeat or redirect privileged action | Signed canonical envelope, exact target/scope, nonce, durable replay store, short expiry, immutable intent digest, agent local policy | Duplicate/redelivery/reboot replay, modified field, wrong target, clock-boundary tests |
| Agent-update compromise | Platform-wide code execution | Offline root/threshold signing design, isolated keys, provenance/SBOM, staged rings, rollback/freeze protection, emergency revocation | Tampered/old/wrong-channel update and signing-key compromise exercise |
| Compromised OPNsense gateway | Traffic interception or tenant pivot | Per-tenant VM/identity/network, no public admin, private constrained management, config validation/backup/rollback, credential rotation, egress limits | External exposure scan, cross-tenant reachability, restore/revoke exercise |
| Database compromise | Bulk disclosure/tampering | Least-privileged roles, encryption, separate key custody, RLS, query audit, egress controls, backups, application-level integrity evidence | Role blast-radius, restore, tamper detection and key-access exercises |
| Build/dependency compromise | Backdoored portal/agent | Pinned dependencies, isolated ephemeral CI, protected branches, review, secretless federation, scans, SBOM, signed provenance/artifacts | Malicious dependency, poisoned cache, unsigned artifact and CI-token tests |
| Certificate rotation/revocation failure | Stolen identity remains valid or fleet outage | Short-lived certs, overlap rotation, revocation distribution, key IDs, emergency kill path, offline grace policy | Rotation at scale, revoked/offline device, clock skew, CA/key rollover tests |
| Regional outage | Loss of control or duplicate jobs | Two UK regions, defined RPO/RTO, tested backups/failover, idempotency/nonces, LKG policy, bounded offline queues | Region isolation, dependency failure, failback, duplicate suppression exercise |
| Audit-log tampering | Repudiation and hidden abuse | Append-only role, hash chaining/batches, external immutable checkpoints/WORM, restricted readers, time sync, alerts, backup | Modify/delete/reorder/truncate tests and independent checkpoint verification |

## Additional abuse cases

An operator attempts to create a generic shell job; schema/catalogue rejects it. A portal user changes `tenant_id`; API identity and RLS deny without confirming resource existence. A valid job is copied to another device; target binding fails. An endpoint reconnects after an outage with expired queued work; agent rejects it. A policy rollout breaks connectivity; health deadline triggers rollback to verified LKG. A gateway is owned; per-tenant isolation and credential scope contain it while its identity is revoked.

## Residual risks and open decisions

RLS misconfiguration, signing-key compromise, privileged insiders, upstream remote-support compromise, endpoint local-administrator attacks, OPNsense zero-days, and correlated regional/cloud failures cannot be eliminated. Isolation tiers, cryptographic/key-custody design, remote-support consent/recording, database recovery architecture, audit WORM provider, security monitoring ownership, vulnerability SLAs, and risk-acceptance authority require human approval.

Review this model at every new data flow, high-risk job type, remote-support decision, tunnel/gateway design, identity change, region design, and release boundary.
