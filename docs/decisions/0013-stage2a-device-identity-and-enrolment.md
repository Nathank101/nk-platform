# ADR-0013: Stage 2A device identity and enrolment profile

- Status: Accepted for Stage 2A design; runtime and production profiles blocked
- Date: 2026-08-12
- Refines: [ADR-0003](0003-device-identity-and-enrolment.md)

## Context

An installer or invitation can be copied, endpoint software can be hostile, and human identities are unsuitable as long-lived device credentials. The design must allow a development implementation without pretending to settle production CA custody or cryptographic policy.

## Decision

The first target is a Windows 11 x64 .NET Windows Service. It generates its private key locally through an `IDeviceKeyStore`; on Windows it requests a machine-scope, non-exportable CNG key where supported. TPM backing is preferred but is not required. A signed PKCS #10 CSR is the proof of possession, and no API accepts private-key material.

A server-generated random invitation token is returned once, stored only as a cryptographic hash and atomically redeemed once. Its server record binds provider, customer/tenant, site, expiry and permitted capabilities. The client does not choose its tenant. A successful exchange issues one separate device identity through an `IDeviceCertificateAuthority` boundary and returns the full initial signed entitlement bound to that server-established tenant/device. Device status is `active`, `suspended`, `revoked` or `retired`; only `active` may renew, heartbeat, receive work or submit receipts.

The result also carries a bounded preference list of normalized HTTPS origins. Each value is an exact authority with lowercase `https`, canonical ASCII DNS/IP text and optional non-default port; credentials, paths, query, fragment, explicit default port and lookalike/noncanonical hosts fail closed. Redirect, `Host` and forwarding headers do not expand that trust list.

Development may use a local CA implementation only after Stage 2B approval. Production CA/HSM provider, certificate and signature algorithms, lifetimes, revocation delivery, clock policy, recovery and break-glass remain explicit human gates.

## Consequences

Identity proves possession of a key, not device health, TPM presence or truthful telemetry. Non-TPM devices have a greater local key-theft risk and must remain distinguishable. Invitation redemption, device creation, certificate record and audit must share an atomic server transaction where possible. Revocation checks cannot rely on an eventually delivered queue message alone.

## Security implications

Raw invitation tokens, private keys and CSR private material must never enter logs, audit or database rows. Error responses do not disclose whether another tenant owns an invitation/device. Enrollment throttling, token lifetime, CA availability, renewal grace and device recovery are not approved by this ADR.
