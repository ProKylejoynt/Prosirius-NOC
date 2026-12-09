# Configuration reference

Configuration is read in this order; later sources win:

1. `appsettings.json`: defaults, no secrets. It is part of the build.
2. `appsettings.{Environment}.json`. In production, `appsettings.Production.json` sits beside the executable. Start from `deploy/windows/appsettings.Production.template.json`. **Never put secrets in it.**
3. Environment variables prefixed `NOC_` (for example `NOC_Database__Provider`), followed by the standard `ASPNETCORE_` variables.
4. **`{DataDirectory}\config\secrets.json`**: the protected secrets file (ADR 0006). The install script sets its folder ACL so only SYSTEM, Administrators and the service account can read it. Start from `deploy/windows/secrets.template.json`.

Start-up validation (`StartupValidator`) stops the application with a clear list of problems if the configuration is unsafe. It does not degrade silently.

## Settings

| Key | Default | Notes |
|---|---|---|
| `Hosting:DataDirectory` | `%ProgramData%\Prosirius\NOC` (production); `<content root>\data` (development) | Holds logs (`logs\noc-*.json`), Data Protection keys (`keys\`), service state (`state\`) and `config\secrets.json`. |
| `Hosting:PublicHostName` | – | Internal DNS name. Documentation and validation only. |
| `Kestrel:Endpoints:Https:Url` | – | **Required outside development.** For example `https://noc.<internal-domain>:443`. HTTP-only start-up is refused. |
| `Kestrel:Endpoints:Https:Certificate:*` | – | `Subject`, `Store=My`, `Location=LocalMachine`. The service account needs read access to the private key. |
| `AllowedHosts` | `*` | Set it to the internal DNS name in production. |
| `Database:Provider` | `PostgreSql` (`Sqlite` in development) | ADR 0004. `Sqlite` outside Development/Testing is refused. |
| `Database:ApplyMigrationsOnStartup` | `false` (`true` in development) | Production runs `Prosirius.Noc.Web.exe --migrate` explicitly. |
| `Database:AllowSqliteInProduction` | `false` | Must stay `false` unless a new ADR approves otherwise. |
| `ConnectionStrings:Noc` | empty | Required. A connection string that contains `Password=` is **only accepted from `secrets.json`** outside development. |
| `Authentication:Mode` | `NotConfigured` | `NotConfigured`, `Entra`, or `DevelopmentTest` (Development/Testing only). |
| `Authentication:BootstrapGroupMappings` | `[]` | `{ "GroupObjectId": "<Entra group GUID>", "Role": "SystemAdministrator", "Description": "..." }`. Applied at start-up so the first administrator can sign in. Role names: `SystemAdministrator`, `NocManager`, `SeniorNocEngineer`, `NocEngineer`, `ReadOnlyUser`, `CustomerUser`. |
| `Authentication:LocalAccounts:Enabled` | `false` (`true` in development) | Application username/password accounts (ADR 0010). Create the first administrator with `Prosirius.Noc.Web.exe --create-local-admin <user-name>`. |
| `Authentication:LocalAccounts:SignInAttemptsPerMinute` | `10` | Per-client-IP limit for local sign-in and change-password. |
| `Authentication:DevelopmentUsers` | `[]` | Development/Testing only. ObjectIds must start with `dev-`. |
| `Entra:Instance` | `https://login.microsoftonline.com/` | Must be https. |
| `Entra:TenantId` / `Entra:ClientId` | – | GUIDs. Multi-tenant values (`common`, `organizations`) are refused. See `entra-id.md`. |
| `Entra:CallbackPath` | `/signin-oidc` | Must match the app registration's redirect URI. |
| `Entra:ClientCertificateThumbprint` | – | **Preferred credential.** Certificate in `LocalMachine\My`. |
| `Entra:ClientSecret` | – | Only accepted from `secrets.json` outside development. |
| `Serilog:*` | Information; framework categories at Warning | Standard Serilog configuration. Logs are compact JSON. |

## Application settings managed in the UI

These are stored in the database, edited on **Settings** (requires `SettingsManage`), and audited:

- Branding: product name, organisation, primary and accent colours. Prosirius is the default.
- Default polling interval: 300 s, within the bounds 60–86,400 s. Per-platform, per-customer and per-device overrides arrive with the connectors, limited by each connector's documented minimum.
- Large-screen rotation playlist: views and an interval of 10–3,600 s.

## Example `secrets.json`

```json
{
  "ConnectionStrings": { "Noc": "Host=localhost;Port=5432;Database=noc;Username=noc_app;Password=<set on host>" },
  "Entra": { "ClientSecret": "<only if no certificate is used>" }
}
```

Connector credentials are **not** stored here. Administrators enter them in the application, where they are encrypted at rest (ADR 0006).
