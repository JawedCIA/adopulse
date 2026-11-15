namespace AdoPulse.Api;

/// <summary>
/// Configuration for the command-line tools (migrate, create-admin): the same appsettings files and
/// environment variables the app reads, then the command's own arguments.
/// </summary>
public static class CommandLineConfiguration
{
    public static IConfigurationRoot Build(string[] args) =>
        new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json", optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(args)
            .Build();
}
