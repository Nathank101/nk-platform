# NK Platform management portal

Next.js 16 App Router portal for Stage 1 human identity and tenant-management views. It contains a responsive application shell, protected routes, server-side typed API access and Development-only identity selection. Production OIDC session integration remains an explicit open decision; there is no custom username/password implementation.

From this directory run `pnpm install --frozen-lockfile`, then `pnpm lint`, `pnpm typecheck`, `pnpm test`, and `pnpm build`. For local development set `NK_DEV_AUTH_ENABLED=true`, `NK_CONTROL_API_URL=http://127.0.0.1:5080`, and `NK_PORTAL_TRUSTED_ORIGINS=http://127.0.0.1:3000,http://localhost:3000`, then run `pnpm dev`.

Sign-in and sign-out accept only exact normalized origins from `NK_PORTAL_TRUSTED_ORIGINS`. Local Compose lists both documented loopback names explicitly. Production entries must use HTTPS; missing, malformed or mixed insecure production configuration fails closed. The portal does not derive this trust from internal request, Host or forwarded-host values, and redirects remain relative.

The Next.js development server separately permits only the exact `127.0.0.1` and `localhost` hosts for development assets. That framework-only development setting is omitted from production configuration and is not used to authorize sign-in or sign-out.

Tenant authorization is never decided in the browser or portal. The API and PostgreSQL RLS remain authoritative.
