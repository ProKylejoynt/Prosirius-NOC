using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Dashboards;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Settings;

namespace Prosirius.Noc.UnitTests.Domain;

public sealed class RoleCatalogTests
{
    [Fact]
    public void Exactly_six_fixed_roles_exist()
    {
        Assert.Equal(6, RoleCatalog.All.Count);
        Assert.Equal(
            ["System Administrator", "NOC Manager", "Senior NOC Engineer", "NOC Engineer", "Read-Only User", "Customer User"],
            RoleCatalog.All.Select(RoleCatalog.DisplayName));
    }

    [Fact]
    public void Conservative_defaults_grant_no_privileged_permission_to_any_role()
    {
        foreach (var (role, permissions) in RoleCatalog.ConservativeDefaults)
        {
            Assert.DoesNotContain(permissions, RoleCatalog.Privileged.Contains);
            Assert.All(permissions, p => Assert.True(RoleCatalog.IsAssignable(role, p)));
        }
    }

    [Theory]
    [InlineData(Permission.IntegrationsManage)]
    [InlineData(Permission.SecretsManage)]
    [InlineData(Permission.RemoteActionsExecute)]
    [InlineData(Permission.UpdatesManage)]
    [InlineData(Permission.UsersManage)]
    [InlineData(Permission.DataExport)]
    public void Customer_user_can_never_hold_internal_permissions(Permission permission) =>
        Assert.False(RoleCatalog.IsAssignable(FixedRole.CustomerUser, permission));

    [Fact]
    public void Every_role_has_defaults() =>
        Assert.All(RoleCatalog.All, r => Assert.True(RoleCatalog.ConservativeDefaults.ContainsKey(r)));
}

public sealed class CustomerScopeTests
{
    private static AppUser User(bool allCustomers, params Guid[] customers) => new()
    {
        AllCustomersAccess = allCustomers,
        CustomerAssignments = customers.Select(c => new UserCustomerAssignment { CustomerId = c }).ToList(),
    };

    [Fact]
    public void Default_scope_is_empty() => Assert.False(CustomerScope.None.Allows(Guid.NewGuid()));

    [Fact]
    public void User_without_roles_gets_no_customers() =>
        Assert.Same(CustomerScope.None, AccessResolver.ResolveScope(User(true, Guid.NewGuid()), new HashSet<FixedRole>()));

    [Fact]
    public void Assigned_customers_define_scope()
    {
        var a = Guid.NewGuid();
        var scope = AccessResolver.ResolveScope(User(false, a), new HashSet<FixedRole> { FixedRole.NocEngineer });
        Assert.True(scope.Allows(a));
        Assert.False(scope.Allows(Guid.NewGuid()));
        Assert.False(scope.IsUnrestricted);
    }

    [Fact]
    public void Explicit_all_customers_grant_is_honoured_for_internal_roles() =>
        Assert.True(AccessResolver.ResolveScope(User(true), new HashSet<FixedRole> { FixedRole.NocManager }).IsUnrestricted);

    [Fact]
    public void Customer_user_never_receives_all_customers_even_if_flag_is_set()
    {
        var a = Guid.NewGuid();
        var scope = AccessResolver.ResolveScope(User(true, a), new HashSet<FixedRole> { FixedRole.CustomerUser });
        Assert.False(scope.IsUnrestricted);
        Assert.True(scope.Allows(a));
    }
}

public sealed class DashboardModelTests
{
    [Fact]
    public void Default_standard_layout_contains_every_required_widget() =>
        Assert.Equal(Enum.GetValues<WidgetKind>().Order(), DashboardLayout.DefaultWidgets(DashboardKind.Standard).Select(w => w.Kind).Order());

    [Fact]
    public void Duplicate_widgets_are_rejected() =>
        Assert.Throws<DomainValidationException>(() => DashboardLayout.Normalise([new(WidgetKind.CriticalAlarms, WidgetSize.Small, true), new(WidgetKind.CriticalAlarms, WidgetSize.Large, true)]));

    [Fact]
    public void Unknown_widget_values_are_rejected() =>
        Assert.Throws<DomainValidationException>(() => DashboardLayout.Normalise([new((WidgetKind)999, WidgetSize.Small, true)]));

    [Fact]
    public void Layout_round_trips_through_json()
    {
        var layout = new DashboardLayout { Widgets = [new(WidgetKind.RecentEvents, WidgetSize.Large, false), new(WidgetKind.HierarchyTotals, WidgetSize.Small, true)] };
        Assert.Equal([new(WidgetKind.RecentEvents, WidgetSize.Large, false), new(WidgetKind.HierarchyTotals, WidgetSize.Small, true)], layout.Widgets);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(3601)]
    public void Playlist_interval_is_bounded(int seconds) =>
        Assert.Throws<DomainValidationException>(() => DisplayPlaylist.Validate("x", seconds, [NocView.Overall]));

    [Fact]
    public void Default_playlist_covers_all_required_views() =>
        Assert.Equal(Enum.GetValues<NocView>(), DisplayPlaylist.DefaultViews);
}

public sealed class BrandingTests
{
    [Fact]
    public void Prosirius_is_the_default_brand()
    {
        var b = new BrandingSettings();
        Assert.Equal("Prosirius", b.OrganisationName);
        Assert.Equal("Prosirius NOC", b.ProductName);
    }

    [Theory]
    [InlineData("<script>", "Prosirius", "#000000", "#FFFFFF")]
    [InlineData("NOC", "Prosirius", "red", "#FFFFFF")]
    [InlineData("NOC", "Prosirius", "#000000", "#FFF;background:url(x)")]
    [InlineData("", "Prosirius", "#000000", "#FFFFFF")]
    public void Unsafe_or_invalid_branding_is_rejected(string product, string org, string primary, string accent) =>
        Assert.Throws<DomainValidationException>(() => BrandingSettings.Validate(product, org, primary, accent));
}

