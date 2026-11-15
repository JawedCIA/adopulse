namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>Marks an endpoint a user who must change their password may still call.</summary>
public sealed class AllowDuringPasswordChangeMetadata;

/// <summary>
/// While a local user must change their password, every endpoint without
/// <see cref="AllowDuringPasswordChangeMetadata"/> answers 403 with a problem the web app recognizes.
/// </summary>
public static class PasswordChangeGate
{
    public const string RequiredType = "urn:adopulse:problem:password-change-required";

    public static TBuilder AllowDuringPasswordChange<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.WithMetadata(new AllowDuringPasswordChangeMetadata());
        return builder;
    }

    public static IApplicationBuilder UsePasswordChangeGate(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.User.HasClaim(SessionCookie.MustChangePasswordClaim, "true")
                && context.GetEndpoint()?.Metadata.GetMetadata<AllowDuringPasswordChangeMetadata>() is null)
            {
                await Results.Problem(
                        title: "Password change required",
                        detail: "Change your password to continue.",
                        statusCode: StatusCodes.Status403Forbidden,
                        type: RequiredType)
                    .ExecuteAsync(context);
                return;
            }
            await next(context);
        });
}
