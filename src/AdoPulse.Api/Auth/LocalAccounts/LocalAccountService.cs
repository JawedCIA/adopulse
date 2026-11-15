using AdoPulse.Api.Audit;
using AdoPulse.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// Sign-in with lockout, password changes, and Admin management of local accounts, each audited in
/// the same save. Passwords are only ever hashed or verified here; no message contains one.
/// </summary>
public sealed class LocalAccountService(
    AdoPulseDbContext db,
    IPasswordHasher<AppUser> hasher,
    DummyPasswordHash dummyHash,
    PasswordPolicy policy,
    IOptions<LocalAccountOptions> options,
    AuditWriter audit,
    TimeProvider time)
{
    public const string TargetType = "user";

    /// <summary>The actor recorded for sign-in attempts, which nobody is signed in for yet.</summary>
    public const string AnonymousActor = "anonymous";

    private const string VersionRequired = "Send the version you loaded, so concurrent edits are detected.";

    /// <summary>
    /// The user when the password is right and the account is enabled and not locked; otherwise null,
    /// for every reason alike. An unknown username still costs one hash.
    /// </summary>
    public async Task<AppUser?> SignInAsync(string? username, string? password, string? clientIp, CancellationToken cancellationToken)
    {
        var name = username?.Trim() ?? "";
        password ??= "";
        var user = UsernameRules.Problem(name) is null
            ? await db.Users.SingleOrDefaultAsync(candidate => candidate.Username == name, cancellationToken)
            : null;

        if (user is null)
        {
            hasher.VerifyHashedPassword(DummyPasswordHash.Placeholder, dummyHash.Value, password);
            // The attempted name is not recorded: it may be a password typed into the wrong field.
            audit.Add(AnonymousActor, clientIp, "auth.sign-in.failed", TargetType, targetId: null);
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        var now = time.GetUtcNow();
        if (!user.Enabled || user.LockoutEnd > now)
        {
            audit.Add(AnonymousActor, clientIp, "auth.sign-in.failed", TargetType, user.Id.ToString(),
                user.Enabled ? "account locked" : "account disabled");
            return await SaveSignInAsync(user: null, cancellationToken);
        }

        if (result == PasswordVerificationResult.Failed)
        {
            user.FailedSignInCount++;
            audit.Add(AnonymousActor, clientIp, "auth.sign-in.failed", TargetType, user.Id.ToString(), "wrong password");
            if (user.FailedSignInCount >= options.Value.MaxFailedSignIns)
            {
                user.FailedSignInCount = 0;
                user.LockoutEnd = now.AddMinutes(options.Value.LockoutMinutes);
                audit.Add(AnonymousActor, clientIp, "auth.locked-out", TargetType, user.Id.ToString(),
                    $"locked for {options.Value.LockoutMinutes} minutes");
            }
            return await SaveSignInAsync(user: null, cancellationToken);
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, password);
        }
        user.FailedSignInCount = 0;
        user.LockoutEnd = null;
        user.LastSignInAt = now;
        audit.Add(user.Username, clientIp, "auth.sign-in.succeeded", TargetType, user.Id.ToString());
        return await SaveSignInAsync(user, cancellationToken);
    }

    /// <summary>Ends every session of the user by changing the security stamp.</summary>
    public async Task SignOutAsync(Guid userId, string? clientIp, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
        if (user is null)
        {
            return;
        }
        user.SecurityStamp = Guid.NewGuid();
        audit.Add(user.Username, clientIp, "auth.signed-out", TargetType, user.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The user's own change: needs the current password, clears must-change, ends other sessions.</summary>
    public async Task<UserOutcome> ChangePasswordAsync(
        Guid userId, string? currentPassword, string? newPassword, string? clientIp, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
        if (user is null)
        {
            return UserOutcome.NotFound();
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword ?? "") == PasswordVerificationResult.Failed)
        {
            // Wrong guesses count toward the same lockout as sign-in, so a stolen session cannot be
            // used to find the password; the lockout also ends every session, the stolen one included.
            user.FailedSignInCount++;
            audit.Add(user.Username, clientIp, "user.password.change-failed", TargetType, user.Id.ToString(), "wrong current password");
            if (user.FailedSignInCount >= options.Value.MaxFailedSignIns)
            {
                user.FailedSignInCount = 0;
                user.LockoutEnd = time.GetUtcNow().AddMinutes(options.Value.LockoutMinutes);
                user.SecurityStamp = Guid.NewGuid();
                audit.Add(user.Username, clientIp, "auth.locked-out", TargetType, user.Id.ToString(),
                    $"locked for {options.Value.LockoutMinutes} minutes after wrong current passwords");
            }
            await SaveAsync(user, cancellationToken);
            errors["currentPassword"] = ["That is not your current password."];
        }
        else
        {
            user.FailedSignInCount = 0;
        }
        var problems = policy.Check(newPassword, user.Username).ToList();
        if (string.Equals(newPassword, currentPassword, StringComparison.Ordinal))
        {
            problems.Add("Choose a password different from the current one.");
        }
        if (problems.Count > 0)
        {
            errors["newPassword"] = [.. problems];
        }
        if (errors.Count > 0)
        {
            return UserOutcome.Invalid(errors);
        }

        user.PasswordHash = hasher.HashPassword(user, newPassword!);
        user.MustChangePassword = false;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = time.GetUtcNow();
        audit.Add(user.Username, clientIp, "user.password.changed", TargetType, user.Id.ToString());
        return await SaveAsync(user, cancellationToken);
    }

    /// <summary>Creates an account. Admin-created accounts must change the password at first sign-in.</summary>
    public async Task<UserOutcome> CreateAsync(
        string? username, string? role, string? password, bool mustChangePassword, string actor, string? clientIp,
        CancellationToken cancellationToken)
    {
        var name = username?.Trim() ?? "";
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (UsernameRules.Problem(name) is { } usernameProblem)
        {
            errors["username"] = [usernameProblem];
        }
        else if (await db.Users.AnyAsync(candidate => candidate.Username == name, cancellationToken))
        {
            errors["username"] = ["Another user already has this username."];
        }
        if (role is null || !AppRoles.IsKnown(role))
        {
            errors["role"] = [RoleProblem];
        }
        if (policy.Check(password, name) is { Count: > 0 } passwordProblems)
        {
            errors["password"] = [.. passwordProblems];
        }
        if (errors.Count > 0)
        {
            return UserOutcome.Invalid(errors);
        }

        var now = time.GetUtcNow();
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = name,
            PasswordHash = "",
            Role = role!,
            Enabled = true,
            MustChangePassword = mustChangePassword,
            SecurityStamp = Guid.NewGuid(),
            Version = Guid.NewGuid(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.PasswordHash = hasher.HashPassword(user, password!);
        db.Users.Add(user);
        audit.Add(actor, clientIp, "user.created", TargetType, user.Id.ToString(), $"username: {name}, role: {role}");
        return await SaveAsync(user, cancellationToken);
    }

    /// <summary>Changes the role and whether the account is enabled; either change ends the user's sessions.</summary>
    public async Task<UserOutcome> UpdateAsync(
        Guid id, string? role, bool? enabled, Guid? version, Guid? actorId, string actor, string? clientIp,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (user is null)
        {
            return UserOutcome.NotFound();
        }
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (role is null || !AppRoles.IsKnown(role))
        {
            errors["role"] = [RoleProblem];
        }
        if (enabled is null)
        {
            errors["enabled"] = ["Say whether the account is enabled."];
        }
        if (version is null)
        {
            errors["version"] = [VersionRequired];
        }
        if (errors.Count > 0)
        {
            return UserOutcome.Invalid(errors);
        }
        if (version != user.Version)
        {
            return UserOutcome.Conflict();
        }

        var losesAdmin = IsActiveAdmin(user) && (role != AppRoles.Admin || enabled == false);
        if (losesAdmin && user.Id == actorId)
        {
            return UserOutcome.Refused("You cannot remove your own Admin role or disable your own account.");
        }
        if (losesAdmin && !await AnotherActiveAdminExistsAsync(user.Id, cancellationToken))
        {
            return UserOutcome.Refused(LastAdmin);
        }

        var changed = new List<string>();
        if (user.Role != role)
        {
            changed.Add($"role: {user.Role} to {role}");
            user.Role = role!;
        }
        if (user.Enabled != enabled)
        {
            changed.Add(enabled == true ? "enabled" : "disabled");
            user.Enabled = enabled!.Value;
        }
        if (changed.Count > 0)
        {
            user.SecurityStamp = Guid.NewGuid();
        }
        user.Version = Guid.NewGuid();
        user.UpdatedAt = time.GetUtcNow();
        audit.Add(actor, clientIp, "user.updated", TargetType, user.Id.ToString(),
            changed.Count == 0 ? null : string.Join(", ", changed));
        return await SaveAsync(user, cancellationToken);
    }

    /// <summary>Sets a temporary password the user must change; unlocks the account and ends its sessions.</summary>
    public async Task<UserOutcome> ResetPasswordAsync(
        Guid id, string? password, Guid? version, string actor, string? clientIp, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (user is null)
        {
            return UserOutcome.NotFound();
        }
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (policy.Check(password, user.Username) is { Count: > 0 } problems)
        {
            errors["password"] = [.. problems];
        }
        if (version is null)
        {
            errors["version"] = [VersionRequired];
        }
        if (errors.Count > 0)
        {
            return UserOutcome.Invalid(errors);
        }
        if (version != user.Version)
        {
            return UserOutcome.Conflict();
        }

        user.PasswordHash = hasher.HashPassword(user, password!);
        user.MustChangePassword = true;
        user.FailedSignInCount = 0;
        user.LockoutEnd = null;
        user.SecurityStamp = Guid.NewGuid();
        user.Version = Guid.NewGuid();
        user.UpdatedAt = time.GetUtcNow();
        audit.Add(actor, clientIp, "user.password.reset", TargetType, user.Id.ToString());
        return await SaveAsync(user, cancellationToken);
    }

    public async Task<UserOutcome> DeleteAsync(
        Guid id, Guid version, Guid? actorId, string actor, string? clientIp, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (user is null)
        {
            return UserOutcome.NotFound();
        }
        if (version != user.Version)
        {
            return UserOutcome.Conflict();
        }
        if (user.Id == actorId)
        {
            return UserOutcome.Refused("You cannot delete your own account.");
        }
        if (IsActiveAdmin(user) && !await AnotherActiveAdminExistsAsync(user.Id, cancellationToken))
        {
            return UserOutcome.Refused(LastAdmin);
        }

        db.Users.Remove(user);
        audit.Add(actor, clientIp, "user.deleted", TargetType, user.Id.ToString(), $"username: {user.Username}");
        return await SaveAsync(user, cancellationToken);
    }

    private const string RoleProblem = "Choose Viewer, Operator, or Admin.";

    private const string LastAdmin = "At least one enabled Admin must remain. Make another user an Admin first.";

    private static bool IsActiveAdmin(AppUser user) => user.Enabled && user.Role == AppRoles.Admin;

    private Task<bool> AnotherActiveAdminExistsAsync(Guid exceptId, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(
            candidate => candidate.Id != exceptId && candidate.Enabled && candidate.Role == AppRoles.Admin, cancellationToken);

    private async Task<AppUser?> SaveSignInAsync(AppUser? user, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return user;
        }
        catch (DbUpdateConcurrencyException)
        {
            // An Admin changed the account during sign-in; fail closed.
            return null;
        }
    }

    private async Task<UserOutcome> SaveAsync(AppUser user, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return UserOutcome.Saved(user);
        }
        catch (DbUpdateConcurrencyException)
        {
            return UserOutcome.Conflict();
        }
    }
}
