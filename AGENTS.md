# Agent and Contributor Instructions

These rules apply to the entire repository. A more specific `AGENTS.md` may strengthen but must not weaken them.

## Current gate

- Stage 1 is complete. The repository is in **Stage 2A: device-trust design only** under explicit human approval dated 2026-08-12. Do not implement Stage 2B, Stage 2C, or any later-stage behavior without a new explicit approval.
- Permitted now: architecture and threat-model changes, ADRs, proposed data/API models, versioned JSON Schemas, non-secret fixtures, component/licence research, and validation checks for those design artifacts.
- Prohibited now: an executable endpoint agent, enrolment or device API endpoints, database migrations for device entities, certificate issuance, private/signing keys, heartbeat or job runtime, NATS job processing, arbitrary command execution, PowerShell dispatch, patch/RMM operations, remote shell/control, remote-support execution, tunnel routing, OPNsense mutation, or production deployment.
- Stage 2A contracts are inert proposals. Passing schema tests does not authorize accepting device traffic or executing a job.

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
