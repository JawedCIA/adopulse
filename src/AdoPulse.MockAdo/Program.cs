using AdoPulse.MockAdo;
using AdoPulse.MockAdo.Demo;

if (args is [DemoInitCommand.Name, ..])
{
    return await DemoInitCommand.RunAsync(args[1..], Console.Out, Console.Error, CancellationToken.None);
}

// A startup failure ends the process with exit code 1 rather than an unhandled exception, which in a container (where
// the mock is process 1) left it running on arm64 (F-075). Only when the mock is the program the process started: in a
// test host (WebApplicationFactory) the exception still reaches the host.
try
{
    var builder = WebApplication.CreateBuilder(args);
    MockHost.ConfigureServices(builder);

    var app = builder.Build();
    MockHost.ConfigurePipeline(app);

    await app.RunAsync();
    return 0;
}
catch (Exception error) when (error is not HostAbortedException
    && System.Reflection.Assembly.GetEntryAssembly() == typeof(Program).Assembly)
{
    await Console.Error.WriteLineAsync($"The mock Azure DevOps Server could not start: {error.Message}");
    return 1;
}

/// <summary>Entry point, public so integration tests can host the mock with WebApplicationFactory.</summary>
public partial class Program;
