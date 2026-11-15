using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth;

/// <summary>Fails startup on a missing or unknown mode, and on DevelopmentLocal outside Development.</summary>
public sealed class AuthOptionsValidator(IHostEnvironment environment) : IValidateOptions<AuthOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();

        switch (options.Mode)
        {
            case AuthModes.Negotiate:
            case AuthModes.LocalAccounts:
                break;
            case AuthModes.DevelopmentLocal:
                if (!environment.IsDevelopment())
                {
                    errors.Add("Auth:Mode DevelopmentLocal is only allowed in the Development environment. Use Negotiate.");
                }
                if (string.IsNullOrWhiteSpace(options.DevelopmentUser.Name))
                {
                    errors.Add("Auth:DevelopmentUser:Name must not be empty.");
                }
                var unknown = options.DevelopmentUser.Roles.Where(role => !AppRoles.IsKnown(role)).ToList();
                if (unknown.Count > 0)
                {
                    errors.Add($"Auth:DevelopmentUser:Roles may contain only {string.Join(", ", AppRoles.All)}; unknown: {string.Join(", ", unknown)}.");
                }
                break;
            default:
                errors.Add($"Auth:Mode must be {AuthModes.Negotiate}, {AuthModes.LocalAccounts}, or {AuthModes.DevelopmentLocal}" +
                    (string.IsNullOrWhiteSpace(options.Mode) ? "; it is not set." : $", not '{options.Mode}'."));
                break;
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
