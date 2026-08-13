# Local infrastructure

This Compose file is a developer convenience for PostgreSQL, NATS JetStream and optional Redis. Published ports bind only to `127.0.0.1`. The container network is an ordinary development bridge: Docker 29 suppresses host port publication for `internal` networks, so that flag cannot be combined with the required host-based workflow. Treat the bridge as connectivity, not a production isolation boundary. Service images retain readable tags but are pinned to reviewed immutable digests for repeatable Stage 1 verification; digest updates require dependency review.

Default host-to-container mappings are deliberately distinct from the common service ports while retaining the standard ports inside each container:

| Service | Loopback host | Container |
|---|---:|---:|
| PostgreSQL | `127.0.0.1:54320` | `5432` |
| NATS client | `127.0.0.1:42220` | `4222` |
| NATS monitoring | `127.0.0.1:18222` | `8222` |
| Redis (optional profile) | `127.0.0.1:16379` | `6379` |
| Control API (`apps` profile) | `127.0.0.1:5080` | `8080` |
| Portal (`apps` profile) | `127.0.0.1:3000` | `3000` |

The host ports may be overridden in `.env`, but must be unique, available and within `1–65535`. Container ports should remain the services' standard ports unless an accompanying service configuration change is reviewed.

`NK_PORTAL_TRUSTED_ORIGINS` is the portal's exact comma-separated browser-origin allowlist. The development template explicitly permits `http://127.0.0.1:3000` and `http://localhost:3000`; update both entries if the portal port changes. Production configuration has no inherited development origins and accepts explicitly configured HTTPS origins only. Host and forwarded-host headers are not trust inputs.

The migration service alone receives the local PostgreSQL bootstrap credential. It provisions separate application, platform-read and audit-write development logins plus the digest of `NK_DATABASE_CONTEXT_CAPABILITY`; the API receives only those role-specific connections and the independent capability, rejects any migration connection in runtime mode, and fails startup if the login privilege contract is wrong. All five secrets must be pairwise distinct, at least 32 characters and free of recognizable example/default/placeholder forms. The checked-in values are deliberately invalid labels: copy the template and replace every one with independently generated disposable development material. This remains a local bootstrap aid, not a production secret-management design.

It deliberately has no Stage 2 endpoint, job-processing, WireGuard, OPNsense, remote-support or other operational control services. The opt-in Stage 1 API and portal are development-only; Compose makes no production TLS, credential-management or deployment claim.

Start core dependencies with `docker compose --env-file infra/local/.env -f infra/local/compose.yaml up -d`. Add `--profile presence` only when testing optional ephemeral state. The opt-in `apps` profile builds the migration job, API and portal after the core dependencies are healthy: `docker compose --env-file infra/local/.env -f infra/local/compose.yaml --profile apps up --build`. Inspect with `docker compose ... config` before starting.
