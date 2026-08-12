# ADR-0005: Outbound control and isolated gateways

- Status: Accepted for planning
- Date: 2026-08-10

## Context

Inbound endpoint/gateway management and public firewall administration materially increase attack surface.

## Decision

Endpoint and gateway control connections are outbound initiated. WireGuard is the future endpoint data plane. Initially operate one isolated OPNsense VM per tenant. OPNsense administration is never public and uses a constrained private operational path. Network access does not grant application authorization.

## Consequences

This reduces exposed services but creates per-tenant capacity, lifecycle and recovery cost. Routing, IPAM, DNS, HA, admin access, update ownership and VM hosting require separate approval before implementation.
