# ADR 0010 — Local username/password accounts

- **Status:** Accepted, 2026-12-08, at Prosirius's request. **This is a requirement change:** Master §8.1 specifies Microsoft Entra ID for initial access. Local accounts are added alongside Entra; they do not replace it.
- **Requirements affected:** Master §8.1 (amended), §8.2–§8.3 (unchanged; they apply to local users too), §14 (audit, secure defaults)

## Context

Prosirius asked for application-held user accounts in addition to Microsoft sign-in, for example so the NOC is usable before the Entra registration is complete and for accounts that are not in the tenant.

## Decision

- Local accounts are **off by default** (`Authentication:LocalAccounts:Enabled`). They work together with any sign-in mode (`NotConfigured`, `Entra`, `DevelopmentTest`). Changing the setting needs a restart.
- **Identity:** each local account is linked to an `AppUser` whose external id is `local:{account id}`. It cannot collide with an Entra object id (a GUID) or a development id (`dev-…`). Local users have no Entra groups, so their roles come **only** from application-level role assignments. Customer scope, the permission matrix, self-escalation rules and audit apply to them exactly as to Entra users.
- **Passwords:**
  - Hashed with PBKDF2-HMAC-SHA256, 600,000 iterations, a 128-bit random salt and a 256-bit key. The hash format is self-describing so the work factor can be raised later.
  - Length 12–128. The password may not contain the user name, and trivially repetitive passwords are rejected.
  - Plaintext is never stored, returned, logged or audited.
- **Brute-force protection:**
  - 5 consecutive failures lock the account for 15 minutes; an administrator can unlock it.
  - Per-client-IP rate limit on the sign-in and change-password endpoints (`SignInAttemptsPerMinute`, default 10).
  - Every failure returns the same generic response, and unknown user names cost the same hashing work, so the endpoint cannot be used to discover accounts.
- **Temporary passwords:**
  - Passwords set by an administrator, on create or reset, are temporary.
  - Until the user replaces one, the session has **no roles, permissions or customers**. This is enforced on the server, and the UI shows only the change-password screen.
- **Session revocation:** a security stamp in the session cookie is checked on every request. A password change or administrator reset issues a new stamp, which ends all other sessions. Disabling the user removes all access immediately.
- **Bootstrap:** the first local System Administrator is created on the host with `Prosirius.Noc.Web.exe --create-local-admin <user-name>`. The password is typed at the console without echo. Running it requires access to the host and the protected configuration, which is the bootstrap trust boundary.
- **Administration:** users with `UsersManage` work on **Access → Local accounts**. They can create accounts (with a temporary password), reset passwords, and unlock accounts. Roles and customers are assigned on the user page. Administrators reset their own password through *Change password*, not the admin reset.
- **Audit:**
  - `authentication/sign-in` (success, or failure with a reason; never the password).
  - `authentication/password-change`.
  - `access/local-account.create`, `access/local-account.password-reset` and `access/local-account.unlock`.

## Consequences

- Local passwords are another credential store that Prosirius must govern. Entra should stay the primary method once configured. Consider limiting local accounts to break-glass administrators. There is no multi-factor authentication for local accounts; Entra provides MFA through Conditional Access.
- Password hashes live in the database, so database backups must be protected (`backup-recovery.md`).
- **Coexistence with Entra:** local accounts stay available when `Authentication:Mode=Entra`. The cookie is the default authentication scheme; with OpenIdConnect as default, only cookies issued by an Entra sign-in would authenticate and local sessions would be anonymous (found on the target host, fixed, and covered by `EntraWithLocalAccountsTests`).
- The first administrator is created on the host with `Prosirius.Noc.Web.exe --create-local-admin <user>` (`docs/operations/deployment.md`). On `PRO-UTELOGY-DEMO` it is `noc-admin` (created 2026-12-09).
- Tests: `LocalAccountTests` and `EntraWithLocalAccountsTests` (integration), `PasswordHashingTests` (unit), and an end-to-end flow in `web/e2e/smoke.spec.ts`.
