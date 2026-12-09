using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Dashboards;
using Prosirius.Noc.Application.Hierarchy;
using Prosirius.Noc.Application.Integrations;
using Prosirius.Noc.Application.Monitoring;
using Prosirius.Noc.Application.Settings;
using Prosirius.Noc.Domain.Dashboards;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Web.Background;
using Prosirius.Noc.Web.Hosting;
using Prosirius.Noc.Web.Security;

namespace Prosirius.Noc.Web.Endpoints;

public sealed record DevLoginRequest(string Key);

public sealed record LocalLoginRequest(string UserName, string Password);
public sealed record RolesRequest(IReadOnlyList<string> Roles);
public sealed record CustomersRequest(IReadOnlyList<Guid> CustomerIds);
public sealed record AccountRequest(bool AllCustomersAccess, bool IsDisabled);
public sealed record PermissionsRequest(IReadOnlyList<string> Permissions);
public sealed record LayoutRequest(IReadOnlyList<WidgetPlacement> Widgets);

public static class ApiEndpoints
{
    public static void MapNocApi(this WebApplication app, NocAuthenticationOptions authOptions)
    {
        MapAuth(app, authOptions);
        var api = app.MapGroup("/api").RequireAuthorization();
        MapHierarchy(api);
        MapAccess(api);
        MapIntegrations(api);
        MapSettings(api);
        MapDashboard(api);
        MapMonitoring(api);
        MapOperations(api);
    }

    private static void MapMonitoring(RouteGroupBuilder api)
    {
        var monitoring = api.MapGroup("/monitoring");
        monitoring.MapGet("/records", (MonitoringService s, Guid? customerId, Guid? instanceId, string? search, int? page, int? pageSize, CancellationToken ct) =>
            s.ListRecordsAsync(customerId, instanceId, search, new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.DashboardView);
        monitoring.MapGet("/records/{id:guid}", (MonitoringService s, Guid id, CancellationToken ct) => s.GetRecordAsync(id, ct)).RequirePermission(Permission.DashboardView);
        monitoring.MapGet("/records/{id:guid}/source-alarm-history", (MonitoringService s, Guid id, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct) => s.GetSourceAlarmHistoryAsync(id, fromUtc, toUtc, ct)).RequirePermission(Permission.DashboardView);
        monitoring.MapPut("/records/{id:guid}/polling", (MonitoringService s, Guid id, RecordPollingRequest r, CancellationToken ct) => s.SetRecordPollingAsync(id, r, ct)).RequirePermission(Permission.IntegrationsManage);
        monitoring.MapGet("/alarms", (MonitoringService s, Guid? customerId, bool? activeOnly, int? page, int? pageSize, CancellationToken ct) =>
            s.ListAlarmsAsync(customerId, activeOnly ?? true, new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.DashboardView);
        monitoring.MapPost("/alarms/{id:guid}/acknowledge", (MonitoringService s, Guid id, CancellationToken ct) => s.AcknowledgeAsync(id, ct)).RequirePermission(Permission.RemoteActionsExecute);
    }

    private static void MapAuth(WebApplication app, NocAuthenticationOptions authOptions)
    {
        var auth = app.MapGroup("/api/auth");

        auth.MapGet("/status", (HttpContext http, IWebHostEnvironment env) => Results.Ok(new
        {
            mode = authOptions.Mode.ToString(),
            environment = env.EnvironmentName,
            isAuthenticated = http.User.Identity?.IsAuthenticated == true,
            localAccountsEnabled = authOptions.LocalAccounts.Enabled,
            developmentUsers = authOptions.Mode == AuthenticationMode.DevelopmentTest
                ? authOptions.DevelopmentUsers.Select(u => new { u.Key, u.DisplayName }).ToList()
                : null,
            message = authOptions.Mode switch
            {
                AuthenticationMode.NotConfigured when authOptions.LocalAccounts.Enabled => "Microsoft sign-in is not configured. Sign in with a local account.",
                AuthenticationMode.NotConfigured => "Sign-in is not configured. An administrator must configure Microsoft Entra ID (see docs/operations/entra-id.md).",
                AuthenticationMode.DevelopmentTest => "DEVELOPMENT TEST SIGN-IN — not for production use.",
                _ => null,
            },
        })).AllowAnonymous();

        auth.MapGet("/antiforgery", (HttpContext http, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(http);
            return Results.Ok(new { token = tokens.RequestToken, headerName = ApiAntiforgeryMiddleware.HeaderName });
        }).AllowAnonymous();

        auth.MapGet("/me", (HttpContext http, ICurrentAccess access) => Results.Ok(AccessAdministrationService.Describe(access.Current) with
        {
            AuthenticationMethod = http.User.FindFirst(NocClaimTypes.AuthenticationMode)?.Value ?? (authOptions.Mode == AuthenticationMode.Entra ? "entra" : null),
            MustChangePassword = http.Items.ContainsKey(AccessContextMiddleware.MustChangePasswordItem),
        })).RequireAuthorization();

        if (authOptions.LocalAccounts.Enabled)
        {
            auth.MapPost("/local-login", (HttpContext http, LocalLoginRequest request) => NocAuthentication.LocalSignInAsync(http, request))
                .AllowAnonymous().RequireRateLimiting(NocRateLimits.SignIn);
            auth.MapPost("/change-password", (HttpContext http, ChangePasswordRequest request) => NocAuthentication.ChangeLocalPasswordAsync(http, request))
                .RequireAuthorization().RequireRateLimiting(NocRateLimits.SignIn);
        }

        auth.MapPost("/logout", async (HttpContext http, IAuditWriter audit) =>
        {
            await audit.WriteNowAsync(new AuditEntry(AuditCategories.Authentication, "sign-out", AuditOutcome.Success));
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization();

        if (authOptions.Mode == AuthenticationMode.DevelopmentTest)
        {
            auth.MapPost("/dev-login", (HttpContext http, DevLoginRequest request) => NocAuthentication.DevelopmentSignInAsync(http, authOptions, request.Key)).AllowAnonymous();
        }

        if (authOptions.Mode == AuthenticationMode.Entra)
        {
            // Outside /api so the OpenID Connect challenge can redirect the browser to Entra ID.
            app.MapGet("/auth/login", (string? returnUrl) =>
            {
                var target = returnUrl is not null && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal) ? returnUrl : "/";
                return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectDefaults.AuthenticationScheme]);
            }).AllowAnonymous();
        }
    }

    private static void MapHierarchy(RouteGroupBuilder api)
    {
        api.MapGet("/customers", (HierarchyService s, string? search, int? page, int? pageSize, CancellationToken ct) => s.ListCustomersAsync(search, new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.HierarchyView);
        api.MapGet("/customers/{id:guid}", (HierarchyService s, Guid id, CancellationToken ct) => s.GetCustomerAsync(id, ct)).RequirePermission(Permission.HierarchyView);
        api.MapPost("/customers", async (HierarchyService s, CustomerRequest r, CancellationToken ct) => { var c = await s.CreateCustomerAsync(r, ct); return Results.Created($"/api/customers/{c.Id}", c); }).RequirePermission(Permission.CustomerCreate);
        api.MapPut("/customers/{id:guid}", (HierarchyService s, Guid id, CustomerRequest r, CancellationToken ct) => s.UpdateCustomerAsync(id, r, ct)).RequirePermission(Permission.HierarchyManage);
        api.MapDelete("/customers/{id:guid}", async (HierarchyService s, Guid id, CancellationToken ct) => { await s.DeleteCustomerAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.HierarchyManage);
        api.MapGet("/customers/{id:guid}/export", async (HierarchyService s, Guid id, CancellationToken ct) =>
        {
            var (fileName, csv) = await s.ExportCustomerHierarchyAsync(id, ct);
            return Results.File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", fileName);
        }).RequirePermission(Permission.DataExport);

        api.MapGet("/customers/{customerId:guid}/sites", (HierarchyService s, Guid customerId, int? page, int? pageSize, CancellationToken ct) => s.ListSitesAsync(customerId, new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.HierarchyView);
        api.MapPost("/customers/{customerId:guid}/sites", async (HierarchyService s, Guid customerId, SiteRequest r, CancellationToken ct) => { var x = await s.CreateSiteAsync(customerId, r, ct); return Results.Created($"/api/sites/{x.Id}", x); }).RequirePermission(Permission.HierarchyManage);
        api.MapGet("/sites/{id:guid}", (HierarchyService s, Guid id, CancellationToken ct) => s.GetSiteAsync(id, ct)).RequirePermission(Permission.HierarchyView);
        api.MapPut("/sites/{id:guid}", (HierarchyService s, Guid id, SiteRequest r, CancellationToken ct) => s.UpdateSiteAsync(id, r, ct)).RequirePermission(Permission.HierarchyManage);
        api.MapDelete("/sites/{id:guid}", async (HierarchyService s, Guid id, CancellationToken ct) => { await s.DeleteSiteAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.HierarchyManage);

        api.MapGet("/sites/{siteId:guid}/rooms", (HierarchyService s, Guid siteId, int? page, int? pageSize, CancellationToken ct) => s.ListRoomsAsync(siteId, new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.HierarchyView);
        api.MapPost("/sites/{siteId:guid}/rooms", async (HierarchyService s, Guid siteId, RoomRequest r, CancellationToken ct) => { var x = await s.CreateRoomAsync(siteId, r, ct); return Results.Created($"/api/rooms/{x.Id}", x); }).RequirePermission(Permission.HierarchyManage);
        api.MapGet("/rooms/{id:guid}", (HierarchyService s, Guid id, CancellationToken ct) => s.GetRoomAsync(id, ct)).RequirePermission(Permission.HierarchyView);
        api.MapPut("/rooms/{id:guid}", (HierarchyService s, Guid id, RoomRequest r, CancellationToken ct) => s.UpdateRoomAsync(id, r, ct)).RequirePermission(Permission.HierarchyManage);
        api.MapDelete("/rooms/{id:guid}", async (HierarchyService s, Guid id, CancellationToken ct) => { await s.DeleteRoomAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.HierarchyManage);

        api.MapGet("/rooms/{roomId:guid}/devices", (HierarchyService s, Guid roomId, int? page, int? pageSize, CancellationToken ct) => s.ListDevicesAsync(roomId, new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.HierarchyView);
        api.MapPost("/rooms/{roomId:guid}/devices", async (HierarchyService s, Guid roomId, DeviceRequest r, CancellationToken ct) => { var x = await s.CreateDeviceAsync(roomId, r, ct); return Results.Created($"/api/devices/{x.Id}", x); }).RequirePermission(Permission.HierarchyManage);
        api.MapGet("/devices/{id:guid}", (HierarchyService s, Guid id, CancellationToken ct) => s.GetDeviceAsync(id, ct)).RequirePermission(Permission.HierarchyView);
        api.MapPut("/devices/{id:guid}", (HierarchyService s, Guid id, DeviceRequest r, CancellationToken ct) => s.UpdateDeviceAsync(id, r, ct)).RequirePermission(Permission.HierarchyManage);
        api.MapDelete("/devices/{id:guid}", async (HierarchyService s, Guid id, CancellationToken ct) => { await s.DeleteDeviceAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.HierarchyManage);

        api.MapGet("/search", (SearchService s, string? q, CancellationToken ct) => s.SearchAsync(q, ct)).RequirePermission(Permission.DashboardView);
    }

    private static void MapAccess(RouteGroupBuilder api)
    {
        var access = api.MapGroup("/access");
        access.MapGet("/local-accounts", (LocalAccountService s, CancellationToken ct) => s.ListAsync(ct)).RequirePermission(Permission.UsersManage);
        access.MapPost("/local-accounts", async (LocalAccountService s, CreateLocalAccountRequest r, CancellationToken ct) => { var a = await s.CreateAsync(r, ct); return Results.Created($"/api/access/users/{a.UserId}", a); }).RequirePermission(Permission.UsersManage);
        access.MapPost("/local-accounts/{userId:guid}/reset-password", async (LocalAccountService s, Guid userId, ResetLocalPasswordRequest r, CancellationToken ct) => { await s.ResetPasswordAsync(userId, r, ct); return Results.NoContent(); }).RequirePermission(Permission.UsersManage);
        access.MapPost("/local-accounts/{userId:guid}/unlock", async (LocalAccountService s, Guid userId, CancellationToken ct) => { await s.UnlockAsync(userId, ct); return Results.NoContent(); }).RequirePermission(Permission.UsersManage);
        access.MapGet("/roles", () => RoleCatalog.All.Select(r => new { role = r.ToString(), displayName = RoleCatalog.DisplayName(r) })).RequirePermission(Permission.UsersManage);
        access.MapGet("/users", (AccessAdministrationService s, int? page, int? pageSize, CancellationToken ct) => s.ListUsersAsync(new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.UsersManage);
        access.MapGet("/users/{id:guid}", (AccessAdministrationService s, Guid id, CancellationToken ct) => s.GetUserAsync(id, ct)).RequirePermission(Permission.UsersManage);
        access.MapPut("/users/{id:guid}/roles", (AccessAdministrationService s, Guid id, RolesRequest r, CancellationToken ct) => s.SetRolesAsync(id, r.Roles, ct)).RequirePermission(Permission.UsersManage);
        access.MapPut("/users/{id:guid}/customers", (AccessAdministrationService s, Guid id, CustomersRequest r, CancellationToken ct) => s.SetCustomersAsync(id, r.CustomerIds, ct)).RequirePermission(Permission.UsersManage);
        access.MapPut("/users/{id:guid}/account", (AccessAdministrationService s, Guid id, AccountRequest r, CancellationToken ct) => s.SetAccountAsync(id, r.AllCustomersAccess, r.IsDisabled, ct)).RequirePermission(Permission.UsersManage);
        access.MapGet("/group-mappings", (AccessAdministrationService s, CancellationToken ct) => s.ListGroupMappingsAsync(ct)).RequirePermission(Permission.UsersManage);
        access.MapPost("/group-mappings", (AccessAdministrationService s, GroupMappingRequest r, CancellationToken ct) => s.CreateGroupMappingAsync(r, ct)).RequirePermission(Permission.UsersManage);
        access.MapDelete("/group-mappings/{id:guid}", async (AccessAdministrationService s, Guid id, CancellationToken ct) => { await s.DeleteGroupMappingAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.UsersManage);
        access.MapGet("/permission-matrix", (AccessAdministrationService s, CancellationToken ct) => s.GetMatrixAsync(ct)).RequirePermission(Permission.UsersManage);
        access.MapPut("/permission-matrix/{role}", (AccessAdministrationService s, string role, PermissionsRequest r, CancellationToken ct) => s.SetRolePermissionsAsync(role, r.Permissions, ct)).RequirePermission(Permission.RolePermissionsManage);
    }

    private static void MapIntegrations(RouteGroupBuilder api)
    {
        var integrations = api.MapGroup("/integrations");
        integrations.MapGet("/types", (IntegrationService s, CancellationToken ct) => s.ListTypesAsync(ct)).RequirePermission(Permission.IntegrationsView);
        integrations.MapGet("/instances", (IntegrationService s, CancellationToken ct) => s.ListInstancesAsync(ct)).RequirePermission(Permission.IntegrationsView);
        integrations.MapPost("/instances", (IntegrationService s, IntegrationInstanceRequest r, CancellationToken ct) => s.CreateInstanceAsync(r, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapPut("/instances/{id:guid}", (IntegrationService s, Guid id, IntegrationInstanceRequest r, CancellationToken ct) => s.UpdateInstanceAsync(id, r, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapDelete("/instances/{id:guid}", async (IntegrationService s, Guid id, CancellationToken ct) => { await s.DeleteInstanceAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.IntegrationsManage);
        integrations.MapPost("/instances/{id:guid}/test", (IntegrationMappingService s, Guid id, CancellationToken ct) => s.TestConnectionAsync(id, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapGet("/instances/{id:guid}/tenants", (IntegrationMappingService s, Guid id, CancellationToken ct) => s.DiscoverTenantsAsync(id, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapGet("/instances/{id:guid}/jobs", (IntegrationMappingService s, Guid id, CancellationToken ct) => s.ListJobsAsync(id, ct)).RequirePermission(Permission.IntegrationsView);
        integrations.MapGet("/instances/{id:guid}/mappings", (IntegrationMappingService s, Guid id, CancellationToken ct) => s.ListAsync(id, ct)).RequirePermission(Permission.IntegrationsView);
        integrations.MapPost("/instances/{id:guid}/mappings", (IntegrationMappingService s, Guid id, MappingRequest r, CancellationToken ct) => s.CreateAsync(id, r, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapPut("/mappings/{id:guid}", (IntegrationMappingService s, Guid id, MappingUpdateRequest r, CancellationToken ct) => s.UpdateAsync(id, r, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapPost("/mappings/{id:guid}/verify", (IntegrationMappingService s, Guid id, CancellationToken ct) => s.VerifyAsync(id, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapDelete("/mappings/{id:guid}", async (IntegrationMappingService s, Guid id, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.IntegrationsManage);
        integrations.MapGet("/mappings/{id:guid}/discoveries", (DiscoveryService s, Guid id, CancellationToken ct) => s.ListAsync(id, ct)).RequirePermission(Permission.IntegrationsView);
        integrations.MapPost("/mappings/{id:guid}/discoveries", (DiscoveryService s, Guid id, CancellationToken ct) => s.StartAsync(id, ct)).RequirePermission(Permission.IntegrationsManage);
        integrations.MapGet("/discoveries/{id:guid}", (DiscoveryService s, Guid id, CancellationToken ct) => s.GetAsync(id, ct)).RequirePermission(Permission.IntegrationsView);
        integrations.MapPost("/discoveries/{id:guid}/apply", (DiscoveryService s, Guid id, DiscoveryApplyRequest r, CancellationToken ct) => s.ApplyAsync(id, r, ct)).RequirePermission(Permission.IntegrationsManage);

        var secrets = api.MapGroup("/secrets");
        secrets.MapGet("/", (SecretService s, CancellationToken ct) => s.ListAsync(ct)).RequirePermission(Permission.SecretsManage);
        secrets.MapPost("/", (SecretService s, SecretWriteRequest r, CancellationToken ct) => s.CreateAsync(r, ct)).RequirePermission(Permission.SecretsManage);
        secrets.MapPut("/{id:guid}", (SecretService s, Guid id, SecretWriteRequest r, CancellationToken ct) => s.RotateAsync(id, r, ct)).RequirePermission(Permission.SecretsManage);
        secrets.MapDelete("/{id:guid}", async (SecretService s, Guid id, CancellationToken ct) => { await s.DeleteAsync(id, ct); return Results.NoContent(); }).RequirePermission(Permission.SecretsManage);
    }

    private static void MapSettings(RouteGroupBuilder api)
    {
        // Branding is not sensitive and is needed before sign-in (title bar and sign-in page).
        api.MapGet("/branding", (SettingsService s, CancellationToken ct) => s.GetBrandingAsync(ct)).AllowAnonymous();
        api.MapPut("/branding", (SettingsService s, BrandingDto r, CancellationToken ct) => s.UpdateBrandingAsync(r, ct)).RequirePermission(Permission.SettingsManage);
        api.MapGet("/settings", (SettingsService s, CancellationToken ct) => s.GetApplicationSettingsAsync(ct)).RequirePermission(Permission.SettingsManage);
        api.MapPut("/settings", (SettingsService s, ApplicationSettingsDto r, CancellationToken ct) => s.UpdateApplicationSettingsAsync(r, ct)).RequirePermission(Permission.SettingsManage);
    }

    private static void MapDashboard(RouteGroupBuilder api)
    {
        var dash = api.MapGroup("/dashboard");
        dash.MapGet("/summary", (DashboardService s, CancellationToken ct) => s.GetSummaryAsync(ct)).RequirePermission(Permission.DashboardView);
        dash.MapGet("/layouts/{kind}", (DashboardService s, DashboardKind kind, CancellationToken ct) => s.GetLayoutAsync(kind, ct)).RequirePermission(Permission.DashboardView);
        dash.MapPut("/layouts/{kind}", (DashboardService s, DashboardKind kind, LayoutRequest r, CancellationToken ct) => s.SaveLayoutAsync(kind, r.Widgets, ct)).RequirePermission(Permission.DashboardView);
        dash.MapDelete("/layouts/{kind}", (DashboardService s, DashboardKind kind, CancellationToken ct) => s.ResetLayoutAsync(kind, ct)).RequirePermission(Permission.DashboardView);
        dash.MapGet("/playlist", (DashboardService s, CancellationToken ct) => s.GetDefaultPlaylistAsync(ct)).RequirePermission(Permission.DashboardView);
        dash.MapPut("/playlist", (DashboardService s, PlaylistDto r, CancellationToken ct) => s.SaveDefaultPlaylistAsync(r, ct)).RequirePermission(Permission.SettingsManage);
    }

    private static void MapOperations(RouteGroupBuilder api)
    {
        api.MapGet("/audit", (AuditQueryService s, string? category, int? page, int? pageSize, CancellationToken ct) => s.ListAsync(category, new PageRequest(page ?? 1, pageSize ?? 50), ct)).RequirePermission(Permission.AuditView);
        api.MapGet("/system/status", (SystemStatusService s, CancellationToken ct) => s.GetAsync(ct)).RequirePermission(Permission.SystemHealthView);
    }
}
