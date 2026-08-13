# ADR-0016: Reuse-first component governance

- Status: Accepted for Stage 2A design; incorporation approvals remain component-specific
- Date: 2026-08-12

## Context

Patch, remote-support, inventory, firewall and tunnel engines are mature security-sensitive domains. Reimplementing them creates avoidable safety and support risk, but unreviewed reuse can introduce licence, telemetry, provenance, trademark, update and supply-chain liabilities.

## Decision

Prefer platform APIs and maintained upstream components behind replaceable NK interfaces. Maintain [COMPONENT-REGISTRY.md](../COMPONENT-REGISTRY.md) with upstream source, licence evidence, obligations, support/telemetry/update notes, replacement boundary and approval state. Re-verify exact versions and transitives before incorporation and at upgrades.

WUA, WinGet, vendor-specific adapters, MeshCentral/MeshAgent, optional osquery, OPNsense and WireGuard are candidates, not dependencies. Tactical RMM is blocked absent a written commercial licence and explicit legal/product approval. GPL, AGPL, source-available and commercial features always require explicit approval; mere network/process separation is not a legal conclusion.

## Consequences

Some integrations will remain unavailable until commercial/legal and security review completes. Provider adapters add engineering cost but reduce lock-in and make kill/replace paths testable. Notices, trademarks, data flows, telemetry, vulnerability response, SBOM/provenance and supported-update cadence become release gates.

## Security implications

An approved licence does not establish software trust. Exact artifacts still require signature/provenance verification, transitive dependency review, vulnerability monitoring, least-privileged integration, telemetry mapping and an emergency disable/replacement path. An upstream compromise must not bypass NK tenant, entitlement, audit or typed-handler controls.
