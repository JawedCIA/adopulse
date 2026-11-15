using System.Globalization;
using System.Security.Claims;
using AdoPulse.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// The LocalAccounts session cookie. It carries only the user id and security stamp (encrypted by
/// Data Protection) plus the absolute expiry in its properties. Every request reloads the user, so
/// a disabled account or a changed stamp ends the session, and roles always come from the database.
/// </summary>
public static class SessionCookie
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;

    public const string StampClaim = "adopulse:security-stamp";

    /// <summary>Present (value "true") while the user must change their password.</summary>
    public const string MustChangePasswordClaim = "adopulse:must-change-password";

    public const string SignInRequiredType = "urn:adopulse:problem:sign-in-required";

    private const string AbsoluteExpiryItem = "adopulse:absolute-expiry";

    private const string RoleIssuer = "AdoPulse";

    public static void Configure(CookieAuthenticationOptions options, LocalAccountOptions settings, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);

        // __Host- needs Secure, Path=/, and no Domain, so a sibling host cannot plant or read it.
        options.Cookie.Name = isDevelopment ? "AdoPulse.Session" : "__Host-AdoPulse";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.Cookie.Path = "/";
        options.ExpireTimeSpan = TimeSpan.FromMinutes(settings.IdleTimeoutMinutes);
        options.SlidingExpiration = true;
        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = ValidateAsync,
            // An API never redirects to a login page: it answers with a problem the web app understands.
            OnRedirectToLogin = context => WriteProblemAsync(context.HttpContext, StatusCodes.Status401Unauthorized,
                "Sign in required", "Sign in to continue.", SignInRequiredType),
            OnRedirectToAccessDenied = context => WriteProblemAsync(context.HttpContext, StatusCodes.Status403Forbidden,
                "Forbidden", "Your role does not allow this.", type: null),
            OnRedirectToLogout = context =>
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return Task.CompletedTask;
            },
        };
    }

    /// <summary>The cookie principal: user id and stamp only.</summary>
    public static ClaimsPrincipal Principal(AppUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(StampClaim, user.SecurityStamp.ToString()),
            ],
            Scheme));
    }

    /// <summary>Properties for a new session, or for a renewed one that keeps <paramref name="absoluteExpiry"/>.</summary>
    public static AuthenticationProperties Properties(DateTimeOffset absoluteExpiry) =>
        new(new Dictionary<string, string?>
        {
            [AbsoluteExpiryItem] = absoluteExpiry.UtcTicks.ToString(CultureInfo.InvariantCulture),
        })
        { IsPersistent = false };

    public static DateTimeOffset? AbsoluteExpiry(AuthenticationProperties? properties) =>
        properties is not null
        && properties.Items.TryGetValue(AbsoluteExpiryItem, out var value)
        && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;

    public static Guid? UserId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var services = context.HttpContext.RequestServices;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var expiry = AbsoluteExpiry(context.Properties);
        var id = context.Principal is null ? null : UserId(context.Principal);
        var stamp = context.Principal?.FindFirstValue(StampClaim);

        AppUser? user = null;
        if (expiry > now && id is not null)
        {
            user = await services.GetRequiredService<AdoPulseDbContext>().Users.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == id, context.HttpContext.RequestAborted);
        }
        if (user is null || !user.Enabled || user.SecurityStamp.ToString() != stamp)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(Scheme);
            return;
        }

        // Only this request's principal gets the name and roles; the cookie keeps id and stamp only.
        var identity = new ClaimsIdentity(Scheme, ClaimTypes.Name, AppRoles.ClaimType);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.Username));
        foreach (var role in AppRoles.Including(user.Role))
        {
            identity.AddClaim(new Claim(AppRoles.ClaimType, role, ClaimValueTypes.String, RoleIssuer));
        }
        if (user.MustChangePassword)
        {
            identity.AddClaim(new Claim(MustChangePasswordClaim, "true"));
        }
        context.ReplacePrincipal(new ClaimsPrincipal(identity));
    }

    private static Task WriteProblemAsync(HttpContext context, int status, string title, string detail, string? type) =>
        Results.Problem(title: title, detail: detail, statusCode: status, type: type).ExecuteAsync(context);
}
