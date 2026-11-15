using AdoPulse.Data;
using Microsoft.AspNetCore.Identity;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// A hash of a random value, made once with the app's hasher. Sign-in checks an unknown username's
/// password against it, so a missing account costs the same time as a wrong password.
/// </summary>
public sealed class DummyPasswordHash(IPasswordHasher<AppUser> hasher)
{
    private readonly Lazy<string> _hash = new(() => hasher.HashPassword(Placeholder, Guid.NewGuid().ToString("N")));

    public static AppUser Placeholder { get; } = new() { Username = "", PasswordHash = "", Role = AppRoles.Viewer };

    public string Value => _hash.Value;
}
