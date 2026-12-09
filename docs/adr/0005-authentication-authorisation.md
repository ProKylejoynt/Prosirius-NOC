# ADR 0005 — Authentication and authorisation

- **Status:** Accepted (Phase 1). The role/permission matrix was **approved on 2026-12-08** (Master §8.2, §19 gate 8 closed), and the Entra app registration was created in the Prosirius tenant on 2026-12-09 (§19 gate 7 partly closed: no group is assigned or mapped yet). Sign-in uses the **authorization-code flow with PKCE**, with the code redeemed through MSAL using the certificate credential; implicit grant is disabled on the registration. The cookie is the default authentication scheme, so Entra and local-account sessions (ADR 0010) coexist.
- **Date:** 2026-12-08
- **Requirements:** Master §8, §14; Q4, Q35, Q51–Q53

## Authentication

`Authentication:Mode` selects one of three modes:

| Mode | Where allowed | Behaviour |
|---|---|---|
| `NotConfigured` (default) | Everywhere | Nobody can sign in. The sign-in page says Entra ID has not been configured. |
| `Entra` | Everywhere | OpenID Connect against the **single Prosirius tenant** (Microsoft.Identity.Web, authorization-code flow) with a cookie session. Tenant ID and client ID must be GUIDs (`common`/`organizations` are rejected). The client credential is a certificate thumbprint (preferred) or a secret supplied through a protected environment variable. It is never stored in appsettings. |
| `DevelopmentTest` | **Only** `Development` and `Testing` environments; start-up fails otherwise | Labelled development personas from configuration. Their object IDs must start with `dev-`, so they cannot collide with real Entra IDs. The UI shows a development banner. |

Session cookie `noc-auth`: HttpOnly, SameSite=Lax, Secure outside development, 8-hour sliding expiry. API calls without a session get **401**; they are never redirected. Sign-in successes and failures are audited.

Group overage: when Entra omits the `groups` claim because the user has too many groups, a warning is logged and the user gets no group-mapped roles. That is fail-closed. The remedy is to assign the relevant groups to the enterprise application (`docs/operations/entra-id.md`).

## Authorisation

- **Effective roles** = roles from Entra groups mapped in `EntraGroupMappings` ∪ application-level `UserRoleAssignments`. Roles come only from the six fixed roles. There are no custom roles.
- **Permissions** come from the `RolePermissions` matrix in the database, seeded with conservative defaults on first run (`docs/security/permission-matrix.md`). System Administrators can edit it, but only within `RoleCatalog.IsAssignable`. Privileged permissions are *never* grantable to Customer User. A System Administrator cannot remove `RolePermissionsManage` from their own role.
- **Customer scope** is resolved per request:
  - `AllCustomers` only for users with the explicit all-customers flag, and never when Customer User is the only role.
  - Otherwise `Restricted` to `UserCustomerAssignments`.
  - Fail-closed `None` when nothing is assigned.
- **Enforcement is server-side on every path:**
  - Endpoint policies `perm:<Permission>` (custom policy provider). Denials return 403 and are audited.
  - Customer scope is applied as **EF Core global query filters** on every customer-owned entity. Out-of-scope direct-object lookups therefore return **404**, not 403, so other customers' IDs are not revealed. Scope applies equally to exports, search, audit and dashboard totals.
  - A `SaveChanges` guard rejects any insert, update or delete of an out-of-scope customer-owned row, which also covers future background jobs. Background jobs must open an explicit, audited system scope (`ICustomerScopeAccessor.BeginSystemScope`).
- **Self-escalation prevention:** users cannot change their own roles, customer assignments or account flags. Only an unrestricted actor can grant all-customers access.
- **CSRF:** unsafe `/api` methods require the `X-XSRF-TOKEN` antiforgery header.

## Consequences

- The UI hides actions the user lacks, but **only the server decides**. Tests call the API directly as each persona (`RoleAuthorizationTests`, `CustomerIsolationTests`).
- Remote actions, integration management, secret management, updates and cross-customer access are off by default. Granting them is a recorded, audited administrator decision.
