# Microsoft Entra ID setup

> **Status (2026-12-09):** the app registration **Prosirius NOC** exists in the Prosirius tenant (`2743cbd8-7d5b-44a2-8cdd-18f9a59c573d`) with client ID `7467cb5f-6699-43d5-9bae-d6e96504f018`, and the target host runs with `Authentication:Mode=Entra`.
> - Group **`PRO_NOC_SG`** was assigned to the enterprise application on 2026-12-09 (Default Access). It is mapped to **SystemAdministrator** through `Authentication:BootstrapGroupMappings` (group `dd467ffe-f45f-4579-9fb6-c3517ff536b9`, audited `group-mapping.bootstrap` on 2026-12-09). Direct members of `PRO_NOC_SG` can sign in with Microsoft as NOC administrators. **The first Microsoft sign-in was confirmed working by Prosirius on 2026-12-09** (§19 gate 7 closed).
> - Local accounts (ADR 0010) keep working.
> - Groups claim: with *groups assigned to the application*, only **direct** membership of `PRO_NOC_SG` is emitted. Members of nested groups do not get the role.

## 0. Scripted registration (used on the target host)

`deploy\windows\New-NocEntraApp.ps1 -HostName <internal-dns-name> [-AdministratorsGroupId <group GUID>]`, run elevated on the NOC host. You complete the Microsoft sign-in yourself; it needs a role that can create app registrations (`Application.ReadWrite.All`, plus `AppRoleAssignment.ReadWrite.All` and `Group.Read.All` when a group is given). It:

1. Creates a client certificate in `LocalMachine\My`, with a non-exportable CNG key, valid 2 years, and grants the service read access to the key.
2. Creates a single-tenant registration with the `https://<host>/signin-oidc` redirect, the certificate as its only credential, and the groups claim limited to *groups assigned to the application*. Implicit ID/access-token issuance stays **off**.
3. Creates the enterprise application with **assignment required** and, if given, assigns the group.
4. Writes the tenant, client ID and certificate thumbprint, and `Mode=Entra`, to `appsettings.Production.json`. Restart the service afterwards.

It refuses to touch an existing registration with the same name. If a step fails before the registration exists, it removes the certificate it created.

Sign-in uses the **authorization-code flow with PKCE**: the code is redeemed by MSAL with the client certificate. The app registration therefore needs no implicit grant and no client secret.

## 1. App registration (tenant administrator)

1. In Entra admin center, go to **App registrations → New registration**.
   - Supported account types: **Accounts in this organizational directory only** (single tenant).
   - Redirect URI: platform **Web**, `https://<internal-dns-name>/signin-oidc`.
2. Record the **Application (client) ID** and **Directory (tenant) ID**.
3. **Certificates & secrets:** upload the public part of a certificate (preferred). Install the certificate with its private key in `LocalMachine\My` on the host and grant `NT SERVICE\ProsiriusNoc` read access to the private key. A client secret also works, but it must then go in `secrets.json` and be rotated before it expires.
4. **Token configuration → Add groups claim:** choose *Security groups*. To avoid group overage for users in many groups, prefer **"Groups assigned to the application"** and assign the role groups to the enterprise application (step 5). On overage, the application logs a warning and grants **no** group-mapped roles (fail-closed).
5. **Enterprise application → Properties:** set *Assignment required* to **Yes**. Under *Users and groups*, assign the NOC role groups.
6. **API permissions:** none beyond sign-in (`openid`, `profile`, `offline_access`). The application does not call Microsoft Graph.
7. **Authentication:** leave implicit grant (ID tokens and access tokens) **off**. The application uses the authorization-code flow with PKCE.

## 2. Groups and roles

Create (or choose) one Entra security group per fixed role that will be used, for example `NOC-SystemAdministrators` and `NOC-Engineers`. Map the group that should hold the first administrators in configuration:

```json
"Authentication": {
  "Mode": "Entra",
  "BootstrapGroupMappings": [
    { "GroupObjectId": "<group object id GUID>", "Role": "SystemAdministrator", "Description": "Initial NOC administrators" }
  ]
},
"Entra": {
  "TenantId": "<tenant GUID>",
  "ClientId": "<client GUID>",
  "ClientCertificateThumbprint": "<thumbprint>"
}
```

Further group mappings are managed in the application (**Access → Entra group mappings**) and audited. Customer assignments are always made in the application: Entra groups grant roles, not customers.

## 3. Verify

1. Restart the service. Start-up validation reports any missing or invalid value.
2. Browse to `https://<internal-dns-name>/`. Choose **Sign in with Microsoft** and complete sign-in.
3. **Access → Users** shows the user with the mapped role. **Audit** shows `authentication / sign-in` events with outcome Success, or Failure for a failed sign-in.

Signing out clears the application session cookie. It does not end the user's Entra session in other applications.
