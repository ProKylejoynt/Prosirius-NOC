# Load testing

`tools/Prosirius.Noc.LoadHarness` drives the real API with concurrent signed-in virtual users and reports latency percentiles, error rates and server resource samples (taken from `/api/system/status`).

## Safety

- It **refuses to run** unless the target reports the `DevelopmentTest` sign-in mode, which the application only allows in the `Development`/`Testing` environments. It cannot run against a production deployment.
- It creates hierarchy records labelled `LOADTEST-<timestamp>` ("load test, not a real customer"). It never creates monitoring data, alarms or connector results.
- Use a throw-away database. The harness does not clean up after itself; delete the database afterwards.

## Run

```powershell
dotnet publish src\Prosirius.Noc.Web -c Release -o artifacts\publish
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:NOC_Hosting__DataDirectory = "$env:TEMP\noc-load"
$env:NOC_ConnectionStrings__Noc = "Data Source=$env:TEMP\noc-load\load.db"
Start-Process artifacts\publish\Prosirius.Noc.Web.exe -ArgumentList '--urls','http://127.0.0.1:5097' -WorkingDirectory artifacts\publish
dotnet run --project tools\Prosirius.Noc.LoadHarness -- --base-url http://127.0.0.1:5097 --devices 5000 --users 20 --duration 120 --out load-5000.json
```

For the PostgreSQL benchmark (ADR 0004), also set `NOC_Database__Provider=PostgreSql` and point `NOC_ConnectionStrings__Noc` at a **benchmark** database.

Options: `--persona`, `--devices`, `--users`, `--duration`, `--think-ms` (default 250), `--seed-concurrency`, `--max-error-rate` (exit code 3 if exceeded), `--out`. Run with `--help` (or any unknown option) to print usage; with no arguments it uses the defaults against `http://localhost:5080`.

## Interpreting the results

- Request classes and their weights are listed in `performance-baseline.md`.
- The CPU figure is server process CPU time divided by wall time × logical processors, so it is a percentage of the whole host.
- Working set comes from the server's own process counters. Sample the database server separately (`Get-Counter '\Process(postgres*)\Working Set - Private'`).
