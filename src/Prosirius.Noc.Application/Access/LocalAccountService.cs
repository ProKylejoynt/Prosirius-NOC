using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Domain.Identity;
using Prosirius.Noc.Domain.Operations;

namespace Prosirius.Noc.Application.Access;

public sealed record LocalAccountDto(Guid UserId, string UserName, string DisplayName, bool IsDisabled, bool MustChangePassword, bool IsLockedOut, DateTime PasswordChangedUtc, DateTime? LastLoginUtc, IReadOnlyList<string> Roles);
public sealed record CreateLocalAccountRequest(string UserName, string DisplayName, string TemporaryPassword);
public sealed record ResetLocalPasswordRequest(string TemporaryPassword);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public enum LocalSignInStatus
{
    Succeeded,
    Failed,
    LockedOut,
}

/// <summary>Result of a local sign-in. Callers must show the same message for Failed and LockedOut details they do not own.</summary>
public sealed record LocalSignInResult(LocalSignInStatus Status, string? ObjectId = null, string? DisplayName = null, string? SecurityStamp = null, bool MustChangePassword = false);

/// <summary>State of a local session, checked on every request.</summary>
public sealed record LocalSessionState(bool Valid, bool MustChangePassword);

/// <summary>
/// Username/password accounts held by the application (ADR 0010; requirement change to Master §8.1).
/// Passwords are PBKDF2-hashed, never returned, logged or audited. Failed attempts lock the account for
/// <see cref="LocalAccount.LockoutDuration"/> after <see cref="LocalAccount.MaxFailedAttempts"/> tries. Passwords
/// set by an administrator are temporary. A changed or reset password invalidates existing sessions through the
/// security stamp.
/// </summary>
public sealed class LocalAccountService(INocDbContext db, ICurrentAccess access, IAuditWriter audit, TimeProvider clock)
{
    public const string AuthenticationMethod = "local";

    // ---- Sign-in -------------------------------------------------------------------------------------------------

    public async Task<LocalSignInResult> SignInAsync(string? userName, string? password, CancellationToken ct)
    {
        var name = LocalAccount.NormaliseUserName(userName);
        var now = clock.GetUtcNow().UtcDateTime;
        if (string.IsNullOrEmpty(password) || password.Length > LocalAccount.PasswordMaxLength || !LocalAccount.IsValidUserName(name))
        {
            PasswordHashing.VerifyAgainstDummy(password ?? string.Empty);
            await FailureAsync("invalid input", null, ct);
            return new LocalSignInResult(LocalSignInStatus.Failed);
        }

        var account = await db.LocalAccounts.SingleOrDefaultAsync(a => a.UserName == name, ct);
        if (account is null)
        {
            PasswordHashing.VerifyAgainstDummy(password);
            await FailureAsync("unknown user name", null, ct);
            return new LocalSignInResult(LocalSignInStatus.Failed);
        }

        if (account.IsLockedOut(now))
        {
            PasswordHashing.VerifyAgainstDummy(password);
            await FailureAsync("locked out", account.UserId, ct);
            return new LocalSignInResult(LocalSignInStatus.LockedOut);
        }

        if (!PasswordHashing.Verify(password, account.PasswordHash))
        {
            account.FailedAttempts++;
            var locked = account.FailedAttempts >= LocalAccount.MaxFailedAttempts;
            if (locked)
            {
                account.LockoutEndUtc = now + LocalAccount.LockoutDuration;
                account.FailedAttempts = 0;
            }

            await db.SaveChangesAsync(ct);
            await FailureAsync(locked ? "wrong password; account locked" : "wrong password", account.UserId, ct);
            return new LocalSignInResult(locked ? LocalSignInStatus.LockedOut : LocalSignInStatus.Failed);
        }

        var user = await db.Users.SingleAsync(u => u.Id == account.UserId, ct);
        if (user.IsDisabled)
        {
            await FailureAsync("account disabled", account.UserId, ct);
            return new LocalSignInResult(LocalSignInStatus.Failed);
        }

        account.FailedAttempts = 0;
        account.LockoutEndUtc = null;
        await db.SaveChangesAsync(ct);
        return new LocalSignInResult(LocalSignInStatus.Succeeded, account.ExternalObjectId, user.DisplayName, account.SecurityStamp, account.MustChangePassword);
    }

    /// <summary>Validates a local session's security stamp and reports whether a password change is pending.</summary>
    public async Task<LocalSessionState> GetSessionStateAsync(string objectId, string? stamp, CancellationToken ct)
    {
        if (!TryParseObjectId(objectId, out var accountId) || string.IsNullOrEmpty(stamp))
        {
            return new LocalSessionState(false, false);
        }

        var account = await db.LocalAccounts.AsNoTracking().Where(a => a.Id == accountId)
            .Select(a => new { a.SecurityStamp, a.MustChangePassword }).SingleOrDefaultAsync(ct);
        return account is null || !string.Equals(account.SecurityStamp, stamp, StringComparison.Ordinal)
            ? new LocalSessionState(false, false)
            : new LocalSessionState(true, account.MustChangePassword);
    }

    /// <summary>The signed-in local user changes their own password. Returns the new security stamp.</summary>
    public async Task<string> ChangeOwnPasswordAsync(string objectId, ChangePasswordRequest request, CancellationToken ct)
    {
        if (!TryParseObjectId(objectId, out var accountId))
        {
            throw new DomainValidationException("account", "Only local accounts can change their password here.");
        }

        var account = await db.LocalAccounts.SingleOrDefaultAsync(a => a.Id == accountId, ct) ?? throw new NotFoundException();
        if (!PasswordHashing.Verify(request.CurrentPassword ?? string.Empty, account.PasswordHash))
        {
            await audit.WriteNowAsync(new AuditEntry(AuditCategories.Authentication, "password-change", AuditOutcome.Failure, "User", account.UserId.ToString(), null, new { reason = "current password incorrect" }), ct);
            throw new DomainValidationException("currentPassword", "The current password is incorrect.");
        }

        ValidatePassword("newPassword", request.NewPassword, account.UserName);
        if (PasswordHashing.Verify(request.NewPassword, account.PasswordHash))
        {
            throw new DomainValidationException("newPassword", "Choose a password different from the current one.");
        }

        SetPassword(account, request.NewPassword, mustChange: false);
        audit.Stage(new AuditEntry(AuditCategories.Authentication, "password-change", AuditOutcome.Success, "User", account.UserId.ToString()));
        await db.SaveChangesAsync(ct);
        return account.SecurityStamp;
    }

    // ---- Administration (UsersManage) ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<LocalAccountDto>> ListAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var rows = await (from a in db.LocalAccounts.AsNoTracking()
                          join u in db.Users.AsNoTracking() on a.UserId equals u.Id
                          orderby a.UserName
                          select new { a, u.DisplayName, u.IsDisabled, u.LastLoginUtc, Roles = u.RoleAssignments.Select(r => r.Role).ToList() })
            .ToListAsync(ct);
        return rows.Select(r => new LocalAccountDto(r.a.UserId, r.a.UserName, r.DisplayName, r.IsDisabled, r.a.MustChangePassword, r.a.IsLockedOut(now), r.a.PasswordChangedUtc, r.LastLoginUtc, r.Roles.Select(x => x.ToString()).OrderBy(x => x).ToList())).ToList();
    }

    /// <summary>Creates a local account with a temporary password. Roles and customers are assigned on the user page.</summary>
    public async Task<LocalAccountDto> CreateAsync(CreateLocalAccountRequest request, CancellationToken ct) =>
        await CreateCoreAsync(request, mustChangePassword: true, initialRoles: [], ct);

    /// <summary>
    /// Host-console bootstrap (<c>--create-local-admin</c>): creates a System Administrator whose password the operator
    /// typed at the console, so no temporary password is involved.
    /// </summary>
    public async Task<LocalAccountDto> CreateBootstrapAdministratorAsync(string userName, string displayName, string password, CancellationToken ct) =>
        await CreateCoreAsync(new CreateLocalAccountRequest(userName, displayName, password), mustChangePassword: false, initialRoles: [FixedRole.SystemAdministrator], ct);

    public async Task ResetPasswordAsync(Guid userId, ResetLocalPasswordRequest request, CancellationToken ct)
    {
        EnsureNotSelf(userId);
        var account = await db.LocalAccounts.SingleOrDefaultAsync(a => a.UserId == userId, ct) ?? throw new NotFoundException();
        ValidatePassword("temporaryPassword", request.TemporaryPassword, account.UserName);
        SetPassword(account, request.TemporaryPassword, mustChange: true);
        account.FailedAttempts = 0;
        account.LockoutEndUtc = null;
        audit.Stage(new AuditEntry(AuditCategories.Access, "local-account.password-reset", AuditOutcome.Success, "User", userId.ToString()));
        await db.SaveChangesAsync(ct);
    }

    public async Task UnlockAsync(Guid userId, CancellationToken ct)
    {
        var account = await db.LocalAccounts.SingleOrDefaultAsync(a => a.UserId == userId, ct) ?? throw new NotFoundException();
        account.FailedAttempts = 0;
        account.LockoutEndUtc = null;
        audit.Stage(new AuditEntry(AuditCategories.Access, "local-account.unlock", AuditOutcome.Success, "User", userId.ToString()));
        await db.SaveChangesAsync(ct);
    }

    // ---- Helpers -------------------------------------------------------------------------------------------------

    private async Task<LocalAccountDto> CreateCoreAsync(CreateLocalAccountRequest request, bool mustChangePassword, FixedRole[] initialRoles, CancellationToken ct)
    {
        var name = LocalAccount.NormaliseUserName(request.UserName);
        var displayName = (request.DisplayName ?? string.Empty).Trim();
        new Validate()
            .That(LocalAccount.IsValidUserName(name), "userName", $"Use {LocalAccount.UserNameMinLength}–{LocalAccount.UserNameMaxLength} characters: lower-case letters, digits, '.', '-', '_' or '@'.")
            .Required("displayName", displayName, UserProvisioningService.DisplayNameMaxLength)
            .ThrowIfInvalid();
        ValidatePassword(mustChangePassword ? "temporaryPassword" : "password", request.TemporaryPassword, name);

        if (await db.LocalAccounts.AnyAsync(a => a.UserName == name, ct))
        {
            throw new ConflictException("A local account with this user name already exists.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var account = new LocalAccount { UserName = name };
        var user = new AppUser { ExternalObjectId = account.ExternalObjectId, DisplayName = displayName, UserPrincipalName = name };
        account.UserId = user.Id;
        SetPassword(account, request.TemporaryPassword, mustChangePassword);
        db.Users.Add(user);
        db.LocalAccounts.Add(account);
        foreach (var role in initialRoles)
        {
            db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = user.Id, Role = role });
        }

        audit.Stage(new AuditEntry(AuditCategories.Access, "local-account.create", AuditOutcome.Success, "User", user.Id.ToString(), null,
            new { userName = name, roles = initialRoles.Select(r => r.ToString()), temporaryPassword = mustChangePassword }));
        await db.SaveChangesAsync(ct);
        return new LocalAccountDto(user.Id, name, displayName, false, mustChangePassword, false, now, null, initialRoles.Select(r => r.ToString()).ToList());
    }

    private void SetPassword(LocalAccount account, string password, bool mustChange)
    {
        account.PasswordHash = PasswordHashing.Hash(password);
        account.PasswordChangedUtc = clock.GetUtcNow().UtcDateTime;
        account.MustChangePassword = mustChange;
        account.SecurityStamp = Guid.NewGuid().ToString("N");
    }

    public static void ValidatePassword(string field, string? password, string userName)
    {
        var value = password ?? string.Empty;
        new Validate()
            .That(value.Length >= LocalAccount.PasswordMinLength, field, $"Use at least {LocalAccount.PasswordMinLength} characters.")
            .That(value.Length <= LocalAccount.PasswordMaxLength, field, $"Use at most {LocalAccount.PasswordMaxLength} characters.")
            .That(value.Length == 0 || value.Distinct().Count() >= 4, field, "Use a less repetitive password.")
            .That(userName.Length == 0 || !value.Contains(userName, StringComparison.OrdinalIgnoreCase), field, "The password must not contain the user name.")
            .ThrowIfInvalid();
    }

    private void EnsureNotSelf(Guid userId)
    {
        if (access.Current.UserId == userId)
        {
            throw new DomainValidationException("userId", "Use Change password for your own account.");
        }
    }

    private Task FailureAsync(string reason, Guid? userId, CancellationToken ct) =>
        audit.WriteNowAsync(new AuditEntry(AuditCategories.Authentication, "sign-in", AuditOutcome.Failure, userId is null ? null : "User", userId?.ToString(), null, new { method = AuthenticationMethod, reason }), ct);

    public static bool TryParseObjectId(string? objectId, out Guid accountId)
    {
        accountId = Guid.Empty;
        return objectId is not null
            && objectId.StartsWith(LocalAccount.ObjectIdPrefix, StringComparison.Ordinal)
            && Guid.TryParseExact(objectId[LocalAccount.ObjectIdPrefix.Length..], "N", out accountId);
    }
}
