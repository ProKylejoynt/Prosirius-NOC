# ADR 0006 — Secret storage

- **Status:** Accepted (Phase 1)
- **Date:** 2026-12-08
- **Requirements:** Master §5.9, §6, §14; Q54

## Decision

- Connector credentials are **administrator-managed through the API/UI** and stored in a dedicated `SecretEntries` table, **separate from ordinary settings**. Integration instances hold only a secret *reference* (`CredentialSecretId`).
- Values are encrypted with **ASP.NET Core Data Protection** (protector purpose `Prosirius.Noc.ConnectorSecrets.v1`).
  - Outside development, the key ring is stored in `{DataDirectory}\keys` and **protected with DPAPI at LocalMachine scope**. Keys are therefore bound to the host, and the service account must be able to read them.
  - In development, keys are stored unprotected in the local `data/keys` folder, which is git-ignored.
- The secret API is **write-only**. It accepts a value and returns metadata only (id, name, purpose, version, last updated); no partial value or hint is returned. Changes are audited without the value, and no endpoint returns plaintext.
- Bootstrap secrets needed before the database is reachable (the database password inside `ConnectionStrings:Noc`, and the Entra client secret if a certificate is not used) are accepted **only from the protected file `{DataDirectory}\config\secrets.json`**. The install script creates its folder with inheritance removed and access limited to SYSTEM, Administrators and the service account. Outside development, start-up **fails** if either value comes from anywhere else (`StartupValidator.IsFromProtectedSecretsFile`). Two places are deliberately rejected:
  - `appsettings*.json` files, which are readable by anyone who can read the install folder;
  - machine or service environment variables, which ordinary local users can read in the registry.

  A certificate in `LocalMachine\My`, with its private key readable by the service account, is preferred for Entra.
- Logs pass through redaction (`SensitiveDataRedactor`) for bearer tokens, JWTs and `password=`/`secret=`/`key=` style pairs, and connection strings are never logged.

## Consequences

- **Backups must include the Data Protection key ring.** Without it, encrypted secrets cannot be decrypted after a restore to another host. Key-ring backup and restore are covered in `docs/operations/backup-recovery.md`. Because DPAPI LocalMachine binds keys to the host, a restore to *different* hardware requires administrators to re-enter connector secrets. This is a documented trade-off: secrets never leave the host in recoverable form.
- Tests check that plaintext never appears in API responses, audit records or the stored column (`DashboardAndSecurityTests`).
