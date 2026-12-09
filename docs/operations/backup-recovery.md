# Backup and recovery

> **Phase 1 status:** automated, scheduled, encrypted, multi-destination backups with restore tests are **Phase 8** work (Master §15.1). Backup destinations, credentials, retention and the notification channel are a pending gate (§19 gate 11). The System page says *Not configured (Phase 8)*. Until then, use the **manual** procedure below. It has not yet been rehearsed on the target host.

## What must be backed up

| Item | Location | Why |
|---|---|---|
| Database | PostgreSQL database `noc` | All configuration, hierarchy, assignments, audit, encrypted secrets |
| **Data Protection key ring** | `C:\ProgramData\Prosirius\NOC\keys\` | **Without it, stored connector secrets cannot be decrypted.** Its DPAPI LocalMachine protection means the keys can only be used on the same Windows installation (ADR 0006). |
| Protected secrets file | `C:\ProgramData\Prosirius\NOC\config\secrets.json` | Database and Entra credentials. Store this backup encrypted and access-controlled. |
| Production settings | `C:\Program Files\Prosirius\NOC\appsettings.Production.json` | Host name, certificate and Entra IDs |
| HTTPS certificate | `LocalMachine\My` (export as PFX with a password, kept separately) | Re-binding after a rebuild |

## Manual backup (administrator)

```powershell
$stamp = Get-Date -Format yyyyMMdd-HHmmss
$dest  = "D:\NocBackups\$stamp"          # an approved destination
New-Item -ItemType Directory $dest | Out-Null
& "C:\Program Files\PostgreSQL\<ver>\bin\pg_dump.exe" -h localhost -U noc_app -Fc -f "$dest\noc.dump" noc
Copy-Item C:\ProgramData\Prosirius\NOC\keys   "$dest\keys" -Recurse
Copy-Item C:\ProgramData\Prosirius\NOC\config "$dest\config" -Recurse
Copy-Item "C:\Program Files\Prosirius\NOC\appsettings.Production.json" $dest
Get-ChildItem $dest -Recurse -File | Get-FileHash -Algorithm SHA256 | Export-Csv "$dest\checksums.csv" -NoTypeInformation
```

`pg_dump` reads the password from `PGPASSWORD` or a `pgpass.conf` file belonging to the administrator running it. Never pass it on the command line.

## Restore (same host)

1. `Stop-Service ProsiriusNoc`.
2. Check the backup's checksums with `Get-FileHash` against `checksums.csv`.
3. Restore the database into a fresh database: `pg_restore -h localhost -U postgres -d noc --clean --if-exists noc.dump`. Alternatively, create `noc_restore`, restore into it, check it, then swap names.
4. Restore `keys\` and `config\` into `C:\ProgramData\Prosirius\NOC\`, keeping the ACLs (re-run `Install-NocService.ps1` to re-apply them).
5. `Start-Service ProsiriusNoc`, then check `/health/ready`, sign in, and look at **Audit** and **Integrations**.

## Restore to a different host

As above, except the Data Protection keys are bound to the original installation by DPAPI, so administrators must **re-enter connector credentials** after the restore. All other data is restored intact.

## Service recovery

Windows service recovery restarts the process (ADR 0009). On restart the application detects the unclean stop and audits `service.recovered-after-interruption`. Phase 2+ polling jobs resume idempotently from persisted state (ADR 0008).
