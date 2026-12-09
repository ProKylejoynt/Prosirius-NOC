# Operator guide

## Daily checks

- **System** page (needs `SystemHealthView`): version, uptime, database reachability, scheduler heartbeat (healthy when the last tick is under 90 seconds old), process memory and CPU, and backup status. Backup reads *Not configured (Phase 8)* until backups exist.
- **Integrations**: every platform shows **Not configured** until its connector has been built from verified documentation. *Not configured* means **no data is being collected**, not that everything is healthy.
- **Audit**: sign-ins, denials (`authorization`), configuration changes, service start, stop and recovery.

## Administration (manual; there is no wizard)

| Task | Where | Permission |
|---|---|---|
| Create a customer | Customers → Add customer | CustomerCreate |
| Add sites, rooms, devices | Customer → Site → Room pages | HierarchyManage |
| Export a customer's hierarchy (CSV) | Customer page → Export hierarchy (CSV) | DataExport |
| Assign customers and roles to a user | Access → user | UsersManage |
| Map an Entra group to a role | Access → Entra group mappings | UsersManage |
| Change the permission matrix | Access → Permission matrix | RolePermissionsManage |
| Branding, default polling, large-screen rotation | Settings | SettingsManage |

Users appear under **Access** after their first sign-in. A new user has **no customers** and sees nothing until customers are assigned. This is fail-closed by design.

## NOC wall display

Open `/noc` on the wall screen and sign in with an account that holds `DashboardView`, using a read-only role. The display rotates through the playlist set in **Settings**. Colour is never the only cue: every state also has a symbol and text.

## Service control (administrator)

```powershell
Get-Service ProsiriusNoc
Restart-Service ProsiriusNoc
Get-Content C:\ProgramData\Prosirius\NOC\logs\noc-*.json -Tail 50
```

Runbooks: `backup-recovery.md` (restore), `update.md` (update and rollback), `troubleshooting.md`. A connector re-authentication runbook will be added with each connector (Phase 2+).
