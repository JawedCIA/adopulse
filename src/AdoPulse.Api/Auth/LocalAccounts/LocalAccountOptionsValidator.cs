using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>Fails startup on settings that would weaken local accounts or cannot work.</summary>
public sealed class LocalAccountOptionsValidator : IValidateOptions<LocalAccountOptions>
{
    public ValidateOptionsResult Validate(string? name, LocalAccountOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        const string Prefix = LocalAccountOptions.SectionName;

        if (options.MinimumPasswordLength < LocalAccountOptions.MinimumPasswordLengthFloor || options.MinimumPasswordLength > PasswordPolicy.MaximumLength)
        {
            errors.Add($"{Prefix}:MinimumPasswordLength must be between {LocalAccountOptions.MinimumPasswordLengthFloor} and {PasswordPolicy.MaximumLength}.");
        }
        if (!string.IsNullOrWhiteSpace(options.BlockedPasswordsPath) && !File.Exists(options.BlockedPasswordsPath))
        {
            errors.Add($"{Prefix}:BlockedPasswordsPath points to a file that does not exist.");
        }
        AtLeastOne(options.MaxFailedSignIns, "MaxFailedSignIns");
        AtLeastOne(options.LockoutMinutes, "LockoutMinutes");
        AtLeastOne(options.IdleTimeoutMinutes, "IdleTimeoutMinutes");
        AtLeastOne(options.AbsoluteLifetimeHours, "AbsoluteLifetimeHours");
        AtLeastOne(options.SignInPermitLimit, "SignInPermitLimit");
        AtLeastOne(options.SignInWindowSeconds, "SignInWindowSeconds");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);

        void AtLeastOne(int value, string setting)
        {
            if (value < 1)
            {
                errors.Add($"{Prefix}:{setting} must be at least 1.");
            }
        }
    }
}
