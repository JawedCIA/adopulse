using AdoPulse.Api;
using AdoPulse.Api.Auth.LocalAccounts;
using AdoPulse.Api.CollectorHosting;
using AdoPulse.Api.Database;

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

var builder = WebApplication.CreateBuilder(args);
ApiHost.ConfigureServices(builder);

var app = builder.Build();
ApiHost.ConfigurePipeline(app);

await app.RunAsync();
return 0;

/// <summary>Entry point, public so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
