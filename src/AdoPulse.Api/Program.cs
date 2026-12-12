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

/// <summary>Entry point, public so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
