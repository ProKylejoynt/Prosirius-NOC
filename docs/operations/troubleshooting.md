# Troubleshooting

## Where to look

| Source | Location |
|---|---|
| Application log (structured JSON, one file per day) | `C:\ProgramData\Prosirius\NOC\logs\noc-YYYYMMDD.json` (development: `src\Prosirius.Noc.Web\data\logs`) |
| **Configuration errors that stopped start-up** | `C:\ProgramData\Prosirius\NOC\logs\startup-errors.log` |
| Service start/stop/crash | Windows **Event Viewer → System**, source *Service Control Manager* |
| In-app | **System** page; **Audit** (filter `error`, `authorization`, `system`) |

Every API response carries an `X-Correlation-ID` header, and the same ID appears in error responses (`correlationId`) and in every log line for that request. Ask users for it.

## Common problems

| Symptom | Cause / fix |
|---|---|
| Service starts and stops immediately | Read `startup-errors.log`. Typical causes: no HTTPS endpoint, SQLite selected in production, password outside `secrets.json`, invalid Entra IDs. |
| `Unable to configure HTTPS endpoint` / certificate errors | Certificate not in `LocalMachine\My`, subject mismatch, or `NT SERVICE\ProsiriusNoc` cannot read the private key. |
| `/health/ready` returns 503 | Database unreachable. Check the PostgreSQL service, the connection string in `secrets.json`, and the `noc_app` login. |
| Sign-in page says Entra is not configured | `Authentication:Mode` is `NotConfigured`. This is expected until `entra-id.md` is complete. |
| User signs in but sees nothing | No customers assigned (fail-closed). Assign customers under **Access**. |
| User signs in but has no menu items | No role: the user's Entra groups are not mapped, or group overage occurred (look for the warning in the log). |
| 403 on an action | The role lacks that permission. Audit shows `authorization` denials with the permission name. |
| 400 *antiforgery* on save | The browser session is stale. Reload the page. |
| Integration shows *Not configured* | Expected. No connector exists before its verified-documentation phase. It cannot be enabled. |
| "Recovered after interruption" in audit | The previous run stopped uncleanly (crash, power loss, forced kill). Check the System event log around that time. |
| Encrypted secrets unreadable after restore | Restored to a different Windows installation, or the `keys\` folder was not restored. Re-enter connector credentials (`backup-recovery.md`). |
