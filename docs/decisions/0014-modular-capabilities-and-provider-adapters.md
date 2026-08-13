# ADR-0014: Modular capabilities and provider adapters

- Status: Accepted for Stage 2A design; commercial bundles and providers remain gated
- Date: 2026-08-12

## Context

NK Platform is expected to sell Firewall, Patching, RMM, Remote Support and Everything offerings while reusing mature upstream components. Separate monolithic agents would multiply signing, support and update risk, while letting an agent or browser assert its own licence would create an authorization flaw.

## Decision

Ship one future signed base agent with narrow, versioned provider interfaces. The control plane maps the authoritative subscription into a signed, expiring, monotonically revisioned list of explicit capability identifiers. The initial complete snapshot is embedded in the successful enrolment result; each successful authenticated heartbeat returns the complete current snapshot, including an empty `revoked` revision after full removal. An endpoint may declare technical support, but the effective set is the intersection of active lifecycle, current server entitlement, reviewed handler catalogue, agent support and local policy. `everything` is a commercial bundle alias, never a capability or authorization wildcard.

Server authorization changes immediately when the subscription changes and a future job release must re-read current lifecycle, entitlement and declaration. A device accepts only a correctly signed, unexpired snapshot bound to its authenticated tenant/device, stable entitlement ID and non-decreasing revision. It retains a verified last-known-good snapshot during an outage but fails closed for capability work at expiry. A capability entitled by the server but absent from the local declaration remains disabled, is reported on heartbeat and cannot be used by a job handler.

Platform APIs are wrapped by `IDeviceKeyStore`, `IInventoryProvider`, `IPatchProvider`, `IRemoteSupportProvider`, `ITunnelProvider` and `IGatewayProvider`. Provider identity/version is inventory evidence, not trust. Unknown provider/capability/version fails closed. Windows 11 x64 is first; Windows Server, Windows ARM64, macOS and Linux require separate adapters and approval.

## Consequences

Provider replacement is testable and subscriptions need not change agent binaries. The abstraction does not erase platform differences; adapter-specific security and lifecycle tests remain necessary. Full snapshots cost more response bytes but make authority unambiguous and independently verifiable. Offline revocation cannot synchronously retract a previously delivered, still-valid snapshot or envelope; short expiries, server-side release denial and the human-approved revocation/offline bound contain that residual risk.

## Security and commercial implications

Each incorporated component requires verified licence/commercial rights, notices, telemetry mapping, update/security ownership and an exit plan. GPL, AGPL, source-available and commercial features require explicit human/legal approval. Tactical RMM code or functionality is blocked without written commercial permission. The registry in [COMPONENT-REGISTRY.md](../COMPONENT-REGISTRY.md) is research, not incorporation approval.
