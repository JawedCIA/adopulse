using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Connections;

public static class DataProtectionRegistration
{
    public const string ApplicationName = "AdoPulse";

    public static IServiceCollection AddAdoPulseDataProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(DataProtectionSettings.SectionName);
        var settings = section.Get<DataProtectionSettings>() ?? new DataProtectionSettings();
        var keysPath = Path.GetFullPath(string.IsNullOrWhiteSpace(settings.KeysPath) ? "data/keys" : settings.KeysPath);

        services.AddOptions<DataProtectionSettings>()
            .Bind(section)
            .PostConfigure(options => options.KeysPath = keysPath)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<DataProtectionSettings>, DataProtectionSettingsValidator>();

        var builder = services.AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToFileSystem(Directory.CreateDirectory(keysPath));

        if (!string.IsNullOrWhiteSpace(settings.CertificatePath) && File.Exists(settings.CertificatePath))
        {
            builder.ProtectKeysWithCertificate(
                X509CertificateLoader.LoadPkcs12FromFile(settings.CertificatePath, settings.CertificatePassword));
        }
        else if (OperatingSystem.IsWindows())
        {
            builder.ProtectKeysWithDpapi();
        }

        services.AddSingleton<SecretProtector>();
        // First among this module's hosted services: stop at startup if the keys cannot protect (F-064).
        services.AddHostedService<DataProtectionStartupCheck>();
        return services;
    }

    private sealed class DataProtectionSettingsValidator(IHostEnvironment environment) : IValidateOptions<DataProtectionSettings>
    {
        public ValidateOptionsResult Validate(string? name, DataProtectionSettings options)
        {
            if (!string.IsNullOrWhiteSpace(options.CertificatePath) && !File.Exists(options.CertificatePath))
            {
                return ValidateOptionsResult.Fail("DataProtection:CertificatePath points to a file that does not exist.");
            }
            if (string.IsNullOrWhiteSpace(options.CertificatePath) && !OperatingSystem.IsWindows() && !environment.IsDevelopment())
            {
                return ValidateOptionsResult.Fail(
                    "DataProtection:CertificatePath is required outside Development on this platform, so the keys that encrypt stored secrets are themselves encrypted at rest.");
            }
            return ValidateOptionsResult.Success;
        }
    }
}
