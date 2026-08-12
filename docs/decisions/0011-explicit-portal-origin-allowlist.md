# ADR-0011: Explicit portal origin allowlist

- Status: Accepted for Stage 1 close-out
- Date: 2026-08-11

## Context

Next.js sees the portal container's internal origin when local Docker publishes the service on a different browser-facing host. Comparing a browser `Origin` header with `request.nextUrl.origin` therefore rejected legitimate development sign-in and sign-out. Deriving trust from `Host` or forwarded headers would instead make proxy configuration part of the security boundary and could permit header spoofing.

## Decision

State-changing browser authentication routes compare the normalized request `Origin` with an explicit comma-separated `NK_PORTAL_TRUSTED_ORIGINS` allowlist. Parsing accepts only complete HTTP(S) origins with no credentials, path, query or fragment. Comparison uses the normalized URI origin exactly; there are no wildcards, substring rules or suffix rules.

Local development explicitly configures both `http://127.0.0.1:3000` and `http://localhost:3000`. Production configuration accepts only HTTPS origins and inherits no development defaults. Missing, malformed, unapproved or partly invalid configuration fails closed. Redirect targets remain relative. Development authentication remains unavailable whenever `NODE_ENV` is production.

Next.js development assets have a separate framework control: `allowedDevOrigins` contains the exact `127.0.0.1` and `localhost` hosts only when `NODE_ENV` is development. It is not an authorization input for authentication routes and is omitted from production configuration.

## Security implications

The browser-visible deployment origin is configuration, not inferred request metadata. `Host`, `X-Forwarded-Host` and `X-Forwarded-Proto` do not grant origin trust. Exact parsing rejects deceptive suffix hosts. Operators must add every legitimate external portal origin deliberately and must protect deployment configuration.

## Consequences and limitations

A wrong or absent allowlist makes sign-in/sign-out unavailable rather than weakening cross-site request protections. Stage 1 validates configuration when a protected route is invoked; a later production deployment gate may add startup-time validation. This origin check complements, but does not replace, the future production BFF session and CSRF design.

## Supersession

This decision does not resolve the production identity provider or BFF implementation decisions in ADR-0006 and ADR-0009.
