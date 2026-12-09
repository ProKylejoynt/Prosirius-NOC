using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Prosirius.Noc.IntegrationTests.Infrastructure;

namespace Prosirius.Noc.IntegrationTests.Api;

/// <summary>Local username/password accounts (ADR 0010): hashing, lockout, temporary passwords, sessions, authorisation.</summary>
[Collection(ApiCollection.Name)]
public sealed class LocalAccountTests(NocApiFactory factory)
{
    // Obviously fake test credentials.
    private const string Temporary = "Temporary-Pass-1234";
    private const string Chosen = "My-Own-Choice-5678";

    private static string NewUserName() => "local." + Guid.NewGuid().ToString("N")[..8];

    private async Task<Guid> CreateAsync(ApiClient admin, string userName, string password = Temporary)
    {
        var response = await admin.PostAsync("/api/access/local-accounts", new { userName, displayName = "Local " + userName, temporaryPassword = password });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("userId").GetGuid();
    }

    private static async Task<JsonElement> MeAsync(ApiClient client) => await client.GetJsonAsync<JsonElement>("/api/auth/me");

    [Fact]
    public async Task Temporary_password_must_be_changed_before_any_access_and_roles_then_apply()
    {
        using var admin = await factory.SignInAsync("admin");
        var userName = NewUserName();
        var userId = await CreateAsync(admin, userName);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"/api/access/users/{userId}/roles", new { roles = new[] { "ReadOnlyUser" } })).StatusCode);

        var (login, client) = await factory.LocalSignInAsync(userName, Temporary);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True((await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mustChangePassword").GetBoolean());
        using (client)
        {
            var me = await MeAsync(client!);
            Assert.True(me.GetProperty("mustChangePassword").GetBoolean());
            Assert.Equal("local", me.GetProperty("authenticationMethod").GetString());
            Assert.Equal(0, me.GetProperty("permissions").GetArrayLength());
            Assert.Equal(HttpStatusCode.Forbidden, (await client!.GetAsync("/api/dashboard/summary")).StatusCode);

            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/auth/change-password", new { currentPassword = "wrong-current-pass", newPassword = Chosen })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/auth/change-password", new { currentPassword = Temporary, newPassword = "short" })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/change-password", new { currentPassword = Temporary, newPassword = Chosen })).StatusCode);

            // The session was re-issued with the new stamp and now carries the assigned role.
            me = await MeAsync(client);
            Assert.False(me.GetProperty("mustChangePassword").GetBoolean());
            Assert.Contains("DashboardView", me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/dashboard/summary")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.LocalSignInAsync(userName, Temporary)).Response.StatusCode);
        var (again, againClient) = await factory.LocalSignInAsync(userName.ToUpperInvariant(), Chosen);
        againClient?.Dispose();
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task Failures_are_generic_and_lock_the_account_until_an_administrator_unlocks_it()
    {
        using var admin = await factory.SignInAsync("admin");
        var userName = NewUserName();
        var userId = await CreateAsync(admin, userName);

        var unknown = await factory.LocalSignInAsync("no-such-" + userName, Temporary);
        var wrong = await factory.LocalSignInAsync(userName, "Wrong-Password-000");
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.Response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.Response.StatusCode);
        Assert.Equal(Title(await unknown.Response.Content.ReadAsStringAsync()), Title(await wrong.Response.Content.ReadAsStringAsync()));

        for (var i = 0; i < 4; i++)
        {
            await factory.LocalSignInAsync(userName, "Wrong-Password-000");
        }

        // Locked: even the correct password is refused, with the same generic response.
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.LocalSignInAsync(userName, Temporary)).Response.StatusCode);
        var list = await admin.GetJsonAsync<JsonElement>("/api/access/local-accounts");
        Assert.True(list.EnumerateArray().Single(x => x.GetProperty("userName").GetString() == userName).GetProperty("isLockedOut").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/local-accounts/{userId}/unlock", new { })).StatusCode);
        var (ok, client) = await factory.LocalSignInAsync(userName, Temporary);
        client?.Dispose();
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Administrator_reset_ends_existing_sessions_and_sets_a_new_temporary_password()
    {
        using var admin = await factory.SignInAsync("admin");
        var userName = NewUserName();
        var userId = await CreateAsync(admin, userName);
        var (_, client) = await factory.LocalSignInAsync(userName, Temporary);
        using (client)
        {
            Assert.Equal(HttpStatusCode.OK, (await client!.GetAsync("/api/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/local-accounts/{userId}/reset-password", new { temporaryPassword = "Reset-Temp-Pass-99" })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.LocalSignInAsync(userName, Temporary)).Response.StatusCode);
        var (ok, newClient) = await factory.LocalSignInAsync(userName, "Reset-Temp-Pass-99");
        newClient?.Dispose();
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Disabled_users_cannot_sign_in()
    {
        using var admin = await factory.SignInAsync("admin");
        var userName = NewUserName();
        var userId = await CreateAsync(admin, userName);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"/api/access/users/{userId}/account", new { allCustomersAccess = false, isDisabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.LocalSignInAsync(userName, Temporary)).Response.StatusCode);
    }

    [Theory]
    [InlineData("engineer")]
    [InlineData("manager")]
    [InlineData("readonly")]
    [InlineData("customer")]
    public async Task Only_users_managers_can_administer_local_accounts(string persona)
    {
        using var client = await factory.SignInAsync(persona);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/access/local-accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/access/local-accounts", new { userName = NewUserName(), displayName = "x", temporaryPassword = Temporary })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/access/local-accounts/{Guid.NewGuid()}/unlock", new { })).StatusCode);
    }

    [Fact]
    public async Task Invalid_and_duplicate_accounts_are_rejected()
    {
        using var admin = await factory.SignInAsync("admin");
        var userName = NewUserName();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/access/local-accounts", new { userName = "x", displayName = "x", temporaryPassword = Temporary })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/access/local-accounts", new { userName = "bad name!", displayName = "x", temporaryPassword = Temporary })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/access/local-accounts", new { userName, displayName = "x", temporaryPassword = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/access/local-accounts", new { userName, displayName = "x", temporaryPassword = userName + "-long-enough" })).StatusCode);
        await CreateAsync(admin, userName);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/api/access/local-accounts", new { userName = userName.ToUpperInvariant(), displayName = "x", temporaryPassword = Temporary })).StatusCode);
    }

    [Fact]
    public async Task Passwords_never_appear_in_responses_or_the_audit_log_and_are_stored_hashed()
    {
        using var admin = await factory.SignInAsync("admin");
        var userName = NewUserName();
        var userId = await CreateAsync(admin, userName);
        await factory.LocalSignInAsync(userName, "Wrong-Password-000");
        await admin.PostAsync($"/api/access/local-accounts/{userId}/reset-password", new { temporaryPassword = "Reset-Temp-Pass-99" });

        var accounts = await admin.Http.GetStringAsync("/api/access/local-accounts");
        var audit = await admin.Http.GetStringAsync("/api/audit?pageSize=200");
        foreach (var text in new[] { accounts, audit })
        {
            Assert.DoesNotContain(Temporary, text, StringComparison.Ordinal);
            Assert.DoesNotContain("Wrong-Password-000", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Reset-Temp-Pass-99", text, StringComparison.Ordinal);
            Assert.DoesNotContain("pbkdf2", text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("local-account.create", audit, StringComparison.Ordinal);
        Assert.Contains("local-account.password-reset", audit, StringComparison.Ordinal);

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        await using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={factory.DatabasePath}");
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT PasswordHash FROM LocalAccounts WHERE UserName = $u";
        cmd.Parameters.AddWithValue("$u", userName);
        var stored = (string)(await cmd.ExecuteScalarAsync())!;
        Assert.StartsWith("pbkdf2-sha256$600000$", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Reset-Temp-Pass-99", stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Local_sign_in_requires_the_antiforgery_token_and_microsoft_sessions_cannot_use_change_password()
    {
        using var anonymous = factory.CreateAnonymousClient();
        var response = await anonymous.PostAsJsonAsync("/api/auth/local-login", new { userName = "whoever", password = Temporary });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var dev = await factory.SignInAsync("engineer");
        Assert.Equal(HttpStatusCode.BadRequest, (await dev.PostAsync("/api/auth/change-password", new { currentPassword = Temporary, newPassword = Chosen })).StatusCode);

        var status = await anonymous.GetFromJsonAsync<JsonElement>("/api/auth/status");
        Assert.True(status.GetProperty("localAccountsEnabled").GetBoolean());
    }

    private static string? Title(string problemJson) => JsonDocument.Parse(problemJson).RootElement.GetProperty("title").GetString();
}
