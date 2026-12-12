namespace AdoPulse.Api.Hosting;

/// <summary>
/// Docker secrets as configuration (F-075). With <c>Secrets:Directory</c> set (compose sets it to /run/secrets), each
/// file in that folder becomes one setting: the file name is the key, with <c>__</c> between sections
/// (<c>DataProtection__CertificatePassword</c> is <c>DataProtection:CertificatePassword</c>), and its content, without a
/// trailing newline, is the value. Secret files win over environment variables and appsettings. Without the setting
/// nothing is read; a folder that does not exist stops startup, so a mistyped mount is not silently ignored.
/// </summary>
public static class SecretFiles
{
    public const string DirectoryKey = "Secrets:Directory";

    public static IConfigurationBuilder AddTo(IConfigurationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // A ConfigurationManager (the web host's) is readable as it is; any other builder is built once to read the setting.
        var current = builder as IConfiguration ?? builder.Build();
        var directory = current[DirectoryKey];
        if (string.IsNullOrWhiteSpace(directory))
        {
            return builder;
        }
        if (!Directory.Exists(directory))
        {
            throw new InvalidOperationException($"{DirectoryKey} names a folder that does not exist ({directory}).");
        }
        return builder.AddKeyPerFile(Path.GetFullPath(directory), optional: false);
    }
}
