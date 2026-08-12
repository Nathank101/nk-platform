# ADR-0008: Local Compose bridge and loopback publication

- Status: Accepted for Stage 1 development
- Date: 2026-08-10

## Context

The local workflow requires host tools and integration tests to reach PostgreSQL, NATS, Redis, the API and the portal through loopback-only published ports. Docker Engine 29 records requested port bindings in `HostConfig` but does not materialize them for containers attached only to a Compose network marked `internal`. The services are healthy inside that network, but host connections are impossible.

## Decision

Use a project-scoped ordinary bridge network for local Compose and retain explicit `127.0.0.1` host bindings on every published port. Validate both rendered Compose configuration and live runtime bindings. Treat this bridge only as local connectivity; it is not a production isolation boundary and must carry no production credentials or customer data.

## Security implications

Loopback publication prevents direct access from external host interfaces, while the ordinary bridge permits container egress and host access that an internal network would deny. A compromised development container therefore has a broader local/network blast radius. Development uses placeholders and fictional data, and production requires separately designed networks, firewall policy, workload identities and secret management.

## Consequences

Host migration tools and PostgreSQL security tests work on Docker 29, and local service health can be verified using the documented ports. Runtime port inspection remains required because source-level Compose validation alone did not detect the suppressed bindings. Image digests and production network controls remain separate approval gates.

## Supersession

This ADR narrows the local-development networking aspects of ADR-0001 and ADR-0007. It does not authorize a production topology.
