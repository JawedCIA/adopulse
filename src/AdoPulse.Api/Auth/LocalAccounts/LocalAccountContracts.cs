using AdoPulse.Data;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>Body of POST /api/auth/sign-in.</summary>
public sealed record SignInRequest(string? Username, string? Password);

/// <summary>Body of POST /api/me/password.</summary>
public sealed record PasswordChangeRequest(string? CurrentPassword, string? NewPassword);

/// <summary>Body of POST /api/admin/users. The password is temporary: the user must change it.</summary>
public sealed record UserCreateRequest(string? Username, string? Role, string? Password);

/// <summary>Body of PUT /api/admin/users/{id}.</summary>
public sealed record UserUpdateRequest(string? Role, bool? Enabled, Guid? Version);

/// <summary>Body of POST /api/admin/users/{id}/password. The password is temporary: the user must change it.</summary>
public sealed record PasswordResetRequest(string? Password, Guid? Version);

/// <summary>A local account as the API returns it: never the hash or the security stamp.</summary>
public sealed record UserResponse(
    Guid Id,
    string Username,
    string Role,
    bool Enabled,
    bool MustChangePassword,
    bool LockedOut,
    DateTimeOffset? LastSignInAt,
    DateTimeOffset CreatedAt,
    Guid Version)
{
    public static UserResponse From(AppUser user, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new(user.Id, user.Username, user.Role, user.Enabled, user.MustChangePassword,
            user.LockoutEnd > now, user.LastSignInAt, user.CreatedAt, user.Version);
    }
}
