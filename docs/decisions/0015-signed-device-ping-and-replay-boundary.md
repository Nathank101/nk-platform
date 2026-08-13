# ADR-0015: Signed `device.ping`, receipts and replay boundary

- Status: Accepted for Stage 2A contract design; implementation and production signing profile blocked
- Date: 2026-08-12
- Refines: [ADR-0004](0004-typed-signed-job-envelope.md)

## Context

Transport authentication cannot prevent a compromised control component from substituting scope, capability or payload, and at-least-once delivery creates replay. Stage 2 needs a harmless proof contract before any operational job catalogue is considered.

## Decision

The version 1 job envelope allows only `device.ping` version 1, requires capability `rmm.device_ping`, targets one tenant and one device, has an authorization ID, issue/not-before/expiry times, nonce, payload digest, signer key ID and detached signature. Its parameters object is empty and no handler may spawn a process, run a script, modify configuration, route traffic, transfer files or invoke a package manager.

Canonical bytes are UTF-8 [RFC 8785 JCS](https://www.rfc-editor.org/rfc/rfc8785) for every envelope member except `signature`, prefixed by the ASCII domain separator `NK-JOB-ENVELOPE-V1` and one NUL byte. `payload_digest` is base64url without padding of SHA-256 over JCS of `parameters`. The signature covers the domain-separated full projection including `payload_digest`. The signer key ID selects an allow-listed server-side verification profile; no attacker-controlled algorithm field exists. The production signature algorithm/key custody remains unapproved.

Before dispatch, an agent must validate schema major/type, exact tenant/device, active identity, entitlement revision/capability, signer/key status, payload digest, signature, time window and nonce. Replay reservation is durable before handler entry. Exact re-delivery returns the persisted receipt; any envelope mismatch for the same job ID/nonce is substitution and is rejected. Receipts bind the envelope digest, device identity, status/time and device signature.

## Consequences

JCS libraries require interoperability test vectors and I-JSON rejection. Clock skew, replay-retention period, signing algorithm, receipt state machine and control-plane recovery remain implementation gates. An envelope signature does not authorize a dangerous handler.

## Security implications

Unknown, modified, unsigned, expired, not-yet-valid, replayed, wrong-scope or unentitled work fails closed before handler dispatch. Cancellation cannot promise to stop already completed work. Generic browser-to-command and arbitrary PowerShell/shell remain prohibited.
