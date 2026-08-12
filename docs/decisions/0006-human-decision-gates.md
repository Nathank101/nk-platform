# ADR-0006: Human decision gates

- Status: Open
- Date: 2026-08-10

## Context

Several choices materially alter security, cost, privacy or operability and cannot be safely inferred during scaffolding.

## Decisions required

| Before stage | Human approval required |
|---|---|
| 1 | Product/security owners; cloud and two UK regions; identity provider; tenant/organisation/role model; supported LTS toolchain; RPO/RTO; audit WORM/retention; privacy/data classification; CI/signing/secrets providers; risk acceptance process |
| 2 | Windows editions/builds; enrolment TTL/binding; certificate hierarchy/algorithms/key storage/rotation/revocation; device recovery and telemetry scope |
| 3 | Policy signing custody; patch catalog/providers; rollout thresholds and maintenance semantics |
| 4 | Initial harmless job catalogue; signer separation; approval tiers; clock skew; replay retention; output policy |
| 5 | Patch sources/licensing; rollback and reboot/user-consent policy; fleet emergency-stop authority |
| 6 | Remote-support vendor (including MeshCentral evaluation), consent/unattended access, recording, retention, file/clipboard transfer |
| 7 | WireGuard control implementation, IPAM, routes, DNS, IPv6, key lifecycle and failure behavior |
| 8 | OPNsense hosting, HA, sizing, image/update ownership, backup, private admin and break-glass model |
| 9 | DNS/firewall/web policy semantics, SLOs/capacity, incident/on-call model, compliance scope and production release authority |

## Decision

No dependent implementation begins until an ADR records named approver, decision date, rationale and constraints.

## Consequences

Some sequencing may change after approval. This is intentional risk control, not a delivery defect.
