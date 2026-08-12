# NK Platform

NK Platform is a security-sensitive, multi-tenant management platform for MSPs. This repository is at **Stage 1: identity, tenancy and audit foundation**.

Stage 1 contains an ASP.NET Core management API, Next.js portal, PostgreSQL migration/RLS model, safe development identities and security tests. No endpoint agent, command execution, patch installation, remote shell, NATS job processing, WireGuard routing, remote-support control, firewall management or OPNsense configuration is implemented.

## Fixed foundations

- Windows 10/11 endpoints; a future C#/.NET Windows Service agent.
- ASP.NET Core control-plane APIs and a Next.js portal.
- PostgreSQL as the system of record, NATS for jobs/events, and optional Redis for presence/ephemeral state.
- Outbound-initiated endpoint and gateway control connections.
- Unique device identities, one-time short-lived enrolment, signed/typed/scoped/expiring jobs, and immutable-evidence-oriented auditing.
- WireGuard for a future endpoint tunnel and one isolated OPNsense VM per tenant initially.
- No public OPNsense administration interfaces and no custom antivirus/EDR engine.
- A future production topology spanning at least two UK regions.

## Repository map

See [Architecture](docs/ARCHITECTURE.md) for component boundaries and data flows, [Security](SECURITY.md) for reporting and non-negotiable controls, and [Roadmap](docs/ROADMAP.md) for gated Stages 1–9.

```text
apps/portal/                 Next.js management portal
services/control-api/       ASP.NET Core management API and SQL migrations
services/job-orchestrator/  Future typed-job coordinator
agents/windows/             Future Windows Service
gateways/controller/        Future gateway control-plane adapter
packages/contracts/         Versioned schemas only
infra/local/                Local infrastructure design
infra/deploy/               Deployment placeholders; no production config
tests/                      Security/contract/integration tests
docs/decisions/             Architecture decision records (ADRs)
tools/                      Safe repository checks
```

## Local prerequisites

Pinned Stage 1 toolchain: .NET SDK 10.0.302, Node.js 24, pnpm 11.16.0, Docker Desktop with Compose v2+, Git and PowerShell 7. See [the Stage 1 guide](docs/STAGE-1.md) for full setup and verification commands.

## Local infrastructure

Copy `infra/local/.env.example` to ignored `infra/local/.env`, replace the development-only password, then run `docker compose --env-file infra/local/.env -f infra/local/compose.yaml config`. Core dependencies start with `docker compose --env-file infra/local/.env -f infra/local/compose.yaml up -d postgres nats`; the opt-in `apps` profile adds migration/seed, API and portal containers. Every published port is loopback-bound and the design is unsuitable for production.

Run `pwsh -File tools/check-stage0.ps1` for Stage 0 structural and secret-pattern checks.

## Status

Stage 0 is complete. Stage 1 is implemented but is not complete until every gate in [ROADMAP.md](docs/ROADMAP.md) has verified evidence. **Do not begin Stage 2 without explicit approval.**
