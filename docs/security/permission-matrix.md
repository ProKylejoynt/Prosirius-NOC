# Fixed-role permission matrix

> **Status: APPROVED** by Prosirius on 2026-12-08, as listed below with no changes (Master §8.2, §19 gate 8 closed). These are the defaults seeded on first run (`RoleCatalog.ConservativeDefaults`). Any later change is an administrator decision recorded in the audit log. After seeding, the matrix is stored in the database. A System Administrator can change it on the **Access** page (permission matrix section), and every change is audited.

Legend: **✓** granted by default · **–** not granted by default (can be granted later by an administrator) · **✗** can never be granted (hard limit enforced in code)

| Permission | System Administrator | NOC Manager | Senior NOC Engineer | NOC Engineer | Read-Only User | Customer User |
|---|:-:|:-:|:-:|:-:|:-:|:-:|
| DashboardView | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| HierarchyView | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| HierarchyManage | ✓ | ✓ | – | – | – | ✗ |
| CustomerCreate | ✓ | – | – | – | – | ✗ |
| UsersManage | ✓ | – | – | – | – | ✗ |
| RolePermissionsManage | ✓ | – | – | – | – | ✗ |
| IntegrationsView | ✓ | ✓ | ✓ | ✓ | – | ✗ |
| IntegrationsManage ⚑ | – | – | – | – | – | ✗ |
| SecretsManage ⚑ | – | – | – | – | – | ✗ |
| SettingsManage | ✓ | – | – | – | – | ✗ |
| AuditView | ✓ | ✓ | – | – | – | ✗ |
| DataExport | – | ✓ | – | – | – | ✗ |
| RemoteActionsExecute ⚑ | – | – | – | – | – | ✗ |
| TicketsCreate ⚑ | – | – | – | – | – | ✗ |
| ReportsView | ✓ | ✓ | ✓ | – | – | – |
| ReportsGenerate | – | – | – | – | – | ✗ |
| BackupsManage ⚑ | – | – | – | – | – | ✗ |
| UpdatesManage ⚑ | – | – | – | – | – | ✗ |
| SystemHealthView | ✓ | ✓ | ✓ | – | – | ✗ |

⚑ = privileged (`RoleCatalog.Privileged`). These are **granted to no role by default**, as Master §8.2 requires ("do not grant remote actions, integration management, updates, secret management … by default"). Connecting the first connector in Phase 2 therefore needs a System Administrator to grant `IntegrationsManage` and `SecretsManage` to a role deliberately. That grant is audited.

**Phase 2 use:** `IntegrationsManage` covers connector instances, connection tests, account mappings, discovery review and polling overrides. `SecretsManage` covers the write-only Secrets page. `RemoteActionsExecute` covers the Utelogy **Acknowledge** action; the server re-checks it on every call and audits success and failure. Viewing monitoring records and alarms needs `DashboardView` and is limited to assigned customers.

## Customer scope (independent of the matrix)

| Rule | Enforcement |
|---|---|
| Every user sees only customers assigned to them (`UserCustomerAssignments`) | EF Core global query filters. Out-of-scope IDs return 404. |
| **No default cross-customer access.** "All customers" is a per-user flag that only an unrestricted administrator can set | `AccessAdministrationService.SetAccountAsync` |
| A user with no assignments sees nothing (fail-closed) | `CustomerScope.None` |
| Customer User can never have all-customers scope, and never more than DashboardView, HierarchyView and ReportsView | `AccessResolver.ResolveScope`, `RoleCatalog.IsAssignable` |
| Writes outside scope are rejected, including from background jobs | `NocDbContext` SaveChanges guard |
| Users cannot change their own roles, assignments or account flags | `AccessAdministrationService.EnsureNotSelf` |
| A System Administrator cannot remove RolePermissionsManage from that role (prevents lock-out) | `AccessAdministrationService.SetRolePermissionsAsync` |
| A customer created by a restricted user is assigned to that user automatically, so it is not orphaned | `HierarchyService.CreateCustomerAsync` |

## Effective roles

Effective roles = roles from Entra group mappings ∪ roles assigned in the application. Bootstrap group mappings from configuration (`Authentication:BootstrapGroupMappings`) let the first administrator sign in. They cannot be deleted in the UI; change them in configuration.

## Tests

`tests/Prosirius.Noc.IntegrationTests/Api/RoleAuthorizationTests.cs` and `CustomerIsolationTests.cs` call the API directly as each persona. Unit tests in `IdentityAndSettingsTests.cs` assert the seeded defaults above, including that no privileged permission is granted.
