# Device contract proposals

These Stage 2A JSON Schemas and fixtures are inert design artifacts. No endpoint, agent, certificate authority, signer, migration or handler consumes them yet. Version `1.0` means contract major 1/minor 0; consumers reject unsupported versions, unknown fields and unknown enum members.

## Catalogue

| Schema | Boundary |
|---|---|
| `v1/enrolment-invitation.schema.json` | Public invitation metadata; deliberately excludes the raw token |
| `v1/enrolment-request.schema.json` | Raw one-time token plus signed PKCS #10 CSR proof; deliberately excludes provider/customer/site claims |
| `v1/enrolment-result.schema.json` | Server-established identity, public certificate chain, full initial signed entitlement and normalized HTTPS origins |
| `v1/device-capability-declaration.schema.json` | Agent-supported providers/capabilities as untrusted evidence |
| `v1/device-entitlement.schema.json` | Signed authoritative active/revoked entitlement snapshot returned after enrolment and heartbeat |
| `v1/device-heartbeat.schema.json` | Bounded identity/liveness and declaration/last-seen-entitlement references; no inventory payload |
| `v1/job-envelope.schema.json` | Signed, exact-device `device.ping` v1 only; empty parameters |
| `v1/device-receipt.schema.json` | Signed bounded ping state with no free-form output |

The closed capability registry is `control.heartbeat`, `rmm.inventory`, `rmm.device_ping`, `patching.assess`, `patching.install`, `remote_support.session` and `firewall.tunnel`. Presence in a declaration means only that an installed provider claims support. Effective authority is the intersection of active device lifecycle, server entitlement revision, reviewed job/provider catalogue, agent support and local policy. `everything` is a billing bundle expansion and never an enum value or wildcard.

## Authoritative entitlement delivery

A successful enrolment result contains the complete signed active entitlement, not only an identifier or revision. Every successful authenticated heartbeat returns the complete current `device-entitlement` snapshot. `entitlement_id` is stable for one device lineage and `revision` increases monotonically; the device accepts only the authenticated tenant/device pair, expected entitlement ID, a non-decreasing revision, an approved signer and a valid signature/time window. Repetition of the same revision is valid only when its signed payload digest is identical. An active snapshot requires non-empty explicit modules/capabilities. A revoked snapshot has a higher revision and empty module/capability lists. The contract checker prevents the embedded initial-entitlement field set from drifting from the standalone snapshot schema.

The control plane authorizes from current subscription/device state, never from an agent cache or declaration. Removing all entitlement creates and audits a revoked revision and immediately blocks server-side capability release; a connected device learns it in its next heartbeat response. A disconnected device may use only its already-validated last-known-good snapshot until `expires_at`, after which capability work fails closed. The still-active device identity may perform only the bounded authority-refresh heartbeat needed to obtain current state; this transport exception grants no `control.heartbeat` telemetry capability or other module. Device-lifecycle revocation still denies the connection itself. Before any future job is released, the server rechecks lifecycle, current entitlement revision and latest declaration; before acceptance, the agent requires the envelope revision/capability to match its current unexpired snapshot and local supported-provider declaration.

An entitled capability absent from the agent declaration never becomes effective. The agent reports `entitlement_capability_unsupported` at its next heartbeat and rejects any such future envelope with `capability_not_supported`. The server must also suppress release when its latest declaration lacks support. This is a safe diagnostic mismatch, not permission for the device to rewrite commercial entitlement.

## Format profiles

Stage 2 device timestamps use one canonical RFC 3339 profile: UTC `Z`, whole seconds, and exact `yyyy-MM-ddTHH:mm:ssZ` text. Impossible dates, offsets, fractional seconds and alternate casing are rejected at the contract boundary. UUIDs use lowercase canonical `8-4-4-4-12` text.

`control_api_origins` entries are normalized origins, not general URLs: exact lowercase `https://`, a lowercase ASCII DNS name or canonical IP literal, and an optional non-default port in `1..65535`. Credentials, paths (including a trailing `/`), query, fragment, explicit `:443`, trailing-dot/empty/invalid labels, percent encoding, Unicode and `xn--` lookalike labels are rejected. A future internationalized hostname policy requires explicit contract review. Schema patterns provide a first bound; `tools/check-json-schemas.ps1` also performs semantic URI parsing and canonical reconstruction.

## Canonicalization boundaries

All digests are SHA-256 encoded as unpadded base64url (43 characters). JSON inputs used for digests/signatures must first satisfy their schema and the I-JSON constraints used by [RFC 8785 JCS](https://www.rfc-editor.org/rfc/rfc8785); duplicate property names and invalid Unicode fail closed.

- `device-capability-declaration.declaration_digest`: JCS of all declaration properties except `declaration_digest`.
- `device-entitlement.payload_digest`: JCS of all entitlement properties except `payload_digest`, `signer_key_id` and `signature`. The signature covers ASCII `NK-DEVICE-ENTITLEMENT-V1`, NUL, then JCS of all properties except `signature` (therefore including the digest and signer key ID).
- `job-envelope.payload_digest`: JCS of the `parameters` object. The signature covers ASCII `NK-JOB-ENVELOPE-V1`, NUL, then JCS of all envelope properties except `signature`.
- `device-receipt.envelope_digest`: the SHA-256 of the preceding job domain separator/NUL/canonical projection. The receipt signature covers ASCII `NK-DEVICE-RECEIPT-V1`, NUL, then JCS of all receipt properties except `signature`.

Signer key IDs select a server-approved verification profile; the message does not carry an attacker-controlled algorithm selector. Production algorithms and key custody remain human-blocked decisions.

## What schema cannot prove

Schemas plus the repository checker validate syntax, declared UUID/date-time/URI formats, normalization bounds and closed vocabulary. Runtime must separately prove: invitation hash match/expiry/atomic use and server-bound scope; CSR signature/key possession; authenticated device/tenant/certificate/lifecycle; certificate chain, time and revocation; entitlement lineage and current subscription-to-capability mapping; declaration/provider intersection; digest/signature/key profile; time ordering and current time/skew; durable nonce/job replay reservation; receipt state transitions; and audit persistence. The fixture manifest distinguishes schema/format-negative cases from expired/substituted inputs that are runtime-invalid and an unsupported-local-capability entitlement that is structurally valid but runtime-restricted.

Run `pwsh -NoProfile -File tools/check-json-schemas.ps1` from the repository root.
