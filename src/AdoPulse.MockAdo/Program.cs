using AdoPulse.MockAdo;
using AdoPulse.MockAdo.Demo;

if (args is [DemoInitCommand.Name, ..])
{
    return await DemoInitCommand.RunAsync(args[1..], Console.Out, Console.Error, CancellationToken.None);
}

var builder = WebApplication.CreateBuilder(args);
MockHost.ConfigureServices(builder);

var app = builder.Build();
MockHost.ConfigurePipeline(app);

await app.RunAsync();
return 0;

/// <summary>Entry point, public so integration tests can host the mock with WebApplicationFactory.</summary>
public partial class Program;
