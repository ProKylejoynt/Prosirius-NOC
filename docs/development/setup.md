# Developer setup

## Prerequisites

- Windows 11 x64.
- .NET SDK **10.0.404** or a later 10.0.4xx patch (pinned in `global.json`).
- Node.js **26.x** and npm 11.
- Microsoft Edge, used by the Playwright end-to-end tests (no browser download).
- Optional: PostgreSQL, to exercise the production provider locally.

## First run

```powershell
dotnet tool restore
dotnet restore --locked-mode
cd web; npm ci; npm run build; cd ..
dotnet run --project src\Prosirius.Noc.Web
```

Open `http://localhost:5080`. The **Development** environment uses:

- SQLite at `src\Prosirius.Noc.Web\data\noc-dev.db`, migrated automatically.
- The labelled **development sign-in** personas: admin, manager, senior, engineer, readonly and customer. These are fake identities with `dev-` object IDs, and the UI shows a development banner. They are refused in any other environment.
- **No monitoring data.** Dashboards show *Not configured* until a verified connector exists. Never add demo monitoring data. Test fixtures belong only in test projects.

For UI work with hot reload, keep the API running and start `npm run dev` in `web\` (Vite on port 5173, proxying `/api`, `/auth` and `/health` to port 5080).

## Tests and checks

| Check | Command |
|---|---|
| Everything (what CI runs) | `powershell -File scripts\validate.ps1` |
| .NET unit + integration tests | `dotnet test --solution Prosirius.Noc.slnx` |
| UI unit tests | `cd web; npx vitest run` |
| UI lint / types / format | `npm run lint`, `npx tsc -b`, `npx prettier --check .` |
| Browser end-to-end | `cd web; npx playwright test` (starts the real host on port 5090 with a temporary database) |
| Non-elevated service smoke test | `deploy\windows\Test-NocConsoleSmoke.ps1 -PublishPath artifacts\publish` |
| Load harness | `docs/operations/load-testing.md` |

## Migrations

The model lives in `Prosirius.Noc.Infrastructure`. Each provider has its own migration assembly. **Add every migration to both:**

```powershell
dotnet ef migrations add <Name> --project src\Prosirius.Noc.Migrations.Sqlite --startup-project src\Prosirius.Noc.Migrations.Sqlite
dotnet ef migrations add <Name> --project src\Prosirius.Noc.Migrations.PostgreSql --startup-project src\Prosirius.Noc.Migrations.PostgreSql
```

`MigrationTests` fails if either provider's migrations are out of date with the model.

## Rules worth repeating

- Never invent vendor API endpoints, fields, limits or actions. Connectors are built only from evidence in `docs/integrations/<vendor>.md` (ADR 0007).
- Every customer-owned entity implements `ICustomerOwned` so the scope filters and write guard apply. Add an isolation test for every new endpoint.
- Do not log secrets or request bodies. Use `SensitiveDataRedactor` for anything that might contain credentials.
