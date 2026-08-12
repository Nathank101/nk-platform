# Agent and Contributor Instructions

These rules apply to the entire repository. A more specific `AGENTS.md` may strengthen but must not weaken them.

## Current gate

- The repository is in Stage 1: identity, tenancy and audit foundation. Do not implement Stage 2+ behavior without explicit human approval.
- Permitted now: the management portal, control API, human identity abstraction, tenant authorization, PostgreSQL RLS, append-only audit, safe development seed data and tests.
- Prohibited now: endpoint agents or enrolment, arbitrary command execution, PowerShell dispatch, patch/RMM operations, remote shell/control, tunnel routing, OPNsense mutation, NATS job processing, signing keys, or production deployment.
- Future device and gateway concepts remain inert data-model or documentation extension points only.

## Security invariants

- Treat every request and record as tenant-scoped. Tenant context must come from authenticated server-side identity, never a browser-supplied tenant ID alone.
- Enforce tenant isolation in service authorization and PostgreSQL row-level security (RLS); background workers must assume explicit, narrowly scoped tenant context.
- Never commit credentials, private keys, tokens, certificates with private material, production hostnames, or customer data. Use `.example` files with obvious non-secret placeholders.
- Endpoint/gateway private keys are generated and retained on-device. Never design an API that accepts their private key material.
- Remote jobs are allow-listed typed contracts with tenant, target, parameters, issuance/expiry, nonce, contract version, signer/key ID, and signature. Agents fail closed on invalid scope, signature, time window, or replay.
- Generic browser-to-shell execution is forbidden. Do not add a generic shell job type or browser-to-command bridge.
- Security-relevant state transitions and privileged reads require append-only audit events with tenant, actor, action, target, request/correlation ID, timestamp, outcome, and integrity evidence.
- Policy/update/config rollouts require staged deployment, last-known-good persistence, health confirmation, and bounded rollback.
- Control connections are outbound initiated. Never expose OPNsense administration publicly.

## Engineering rules

- Threat-model new trust boundaries before implementation.
- Version external API and message contracts; consumers must reject unsupported major versions.
- Prefer least privilege, deny by default, short-lived credentials, idempotency, and bounded retries.
- Add positive, negative, cross-tenant, replay, expiry, authorization, and audit tests for security-sensitive changes.
- Keep logs free of secrets and sensitive payloads; use opaque identifiers.
- Record consequential architectural changes as ADRs.
- Update ROADMAP acceptance criteria only through review; never mark a stage complete without evidence.

## Change checklist

1. Confirm stage authorization and affected trust boundaries.
2. Identify tenant, identity, authorization, audit, rollback, and availability impacts.
3. Update contracts/docs/ADRs before or with code.
4. Run relevant format, unit, contract, integration, isolation, and secret checks.
5. Report limitations and unresolved risks; do not silently weaken controls.
