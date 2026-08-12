# ADR-0004: Typed signed job envelope

- Status: Proposed; cryptographic and safety review required
- Date: 2026-08-10

## Context

Remote actions create exceptional fleet-wide risk. Transport security and technician authentication do not prevent replay, substitution, overbroad scope, or service compromise.

## Decision

Only allow reviewed, versioned job types with bounded parameters and dedicated agent handlers. Sign a canonical envelope bound to tenant, exact device, intent digest, type/version, issuance/expiry, nonce, approval and signer. Persist replay state across restarts and audit intent through receipt. Generic shell, arbitrary PowerShell, and browser-to-command bridges are prohibited.

## Consequences

The job catalogue grows deliberately. Signing keys need isolated custody/rotation and high availability without exposing them to the API. Signing does not replace authorization, approval, local policy, safe handlers or rollback.
