# ADR-0003: Device identity and enrolment

- Status: Proposed; cryptographic review required
- Date: 2026-08-10

## Context

Endpoints/gateways need unique identity while installers and enrolment tokens may be stolen.

## Decision

Generate private keys on-device using the strongest approved non-exportable Windows facility where supported. Send only proof/public key. Use atomic, one-time, short-lived, tenant/audience/purpose-bound enrolment tokens stored only as hashes. Issue short-lived independently revocable certificates and support overlapping rotation.

## Consequences

Legacy hardware behavior, attestation, CA topology, algorithms, TTL, recovery and revocation transport require approval and testing. Identity proves key possession, not endpoint health.
