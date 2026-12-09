# ADR 0003 — Frontend hosting

- **Status:** Accepted (Phase 1)
- **Date:** 2026-12-08
- **Requirements:** Master §5.4, §10.2, §14

## Decision

The React SPA is built with Vite into `src/Prosirius.Noc.Web/wwwroot` and **served by the same ASP.NET Core process** as the API, from one origin and one HTTPS binding.

- `/api/*` is the API. Unknown `/api` routes return 404. They never fall through to the SPA.
- `/health/live` and `/health/ready` are the health endpoints.
- All other paths fall back to `index.html` for client-side routing.
- During development, the Vite dev server (`npm run dev`) proxies `/api`, `/auth` and `/health` to `http://localhost:5080`.

## Rationale

- One origin, so **no CORS policy is registered**. A test checks that cross-origin requests receive no CORS grant.
- Cookie authentication plus an antiforgery header token (`X-XSRF-TOKEN`) protects every state-changing `/api` call.
- One process to deploy, patch and recover. There is no separate web server or Node runtime on the host.
- A strict Content-Security-Policy (`default-src 'self'; script-src 'self'`; inline styles only) is possible because all assets are bundled and same-origin.

## Consequences

- Deployment publishes the .NET app after `npm run build`. The validation script performs both steps.
- `wwwroot` is a build output and is git-ignored.
