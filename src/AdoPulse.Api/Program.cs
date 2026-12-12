using AdoPulse.Api;
using AdoPulse.Api.Auth.LocalAccounts;
using AdoPulse.Api.CollectorHosting;
using AdoPulse.Api.Database;
using AdoPulse.Api.Documentation;
using AdoPulse.Api.Health;

if (args is [HealthCommand.Name, ..])
{
    return await HealthCommand.RunAsync(args[1..], Environment.GetEnvironmentVariable, Console.Out, Console.Error, CancellationToken.None);
}
if (args is [MigrateCommand.Name, ..])
{
    return await MigrateCommand.RunAsync(args[1..], Console.Out, Console.Error, CancellationToken.None);
}
if (args is [CollectorCommand.Name, ..])
{
    return await CollectorCommand.RunAsync(args[1..], Console.Out, Console.Error, CancellationToken.None);
}
if (args is [CreateAdminCommand.Name, ..])
{
    // A terminal gets a hidden prompt (typed twice); piped input is read as one line.
    var interactive = !Console.IsInputRedirected;
    using TextReader input = interactive ? new HiddenConsoleInput() : Console.In;
    return await CreateAdminCommand.RunAsync(args[1..], input, Console.Out, Console.Error, CancellationToken.None, interactive);
}

// A startup failure (a missing setting, a certificate that will not open) ends the process with exit code 1. Returning
// it, rather than letting the exception escape Main, matters in a container: there the app is process 1, and on arm64
// an unhandled exception's abort left it running, so Docker never saw it stop or restarted it (F-075).
// Only when AdoPulse is the program the process started: hosted by a test (WebApplicationFactory, which also stops
// Program on purpose with HostAbortedException) or by the OpenAPI tool, the exception still reaches the host.
try
{
    var generatingDocument = OpenApiDocumentGeneration.IsRunning;
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        // Build-time OpenAPI generation runs in Development with a throwaway setup (see OpenApiDocumentGeneration).
        EnvironmentName = generatingDocument ? Environments.Development : null,
    });
    if (generatingDocument)
    {
        builder.Configuration.AddInMemoryCollection(OpenApiDocumentGeneration.Settings);
    }
    ApiHost.ConfigureServices(builder);

    var app = builder.Build();
    ApiHost.ConfigurePipeline(app);

    await app.RunAsync();
    return 0;
}
catch (Exception error) when (error is not HostAbortedException
    && System.Reflection.Assembly.GetEntryAssembly() == typeof(Program).Assembly)
{
    // The message names the setting at fault and never holds a secret; the host has already logged the details.
    await Console.Error.WriteLineAsync($"AdoPulse could not start: {error.Message}");
    return 1;
}

/// <summary>Entry point, public so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
