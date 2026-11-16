using AdoPulse.Api.Connections;
using AdoPulse.Api.Database;
using AdoPulse.Collector;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.CollectorHosting;

/// <summary>
/// <c>AdoPulse.Api collector</c>: runs only the collector, with no web server, for larger installs
/// (docs/ARCHITECTURE.md, Hosting the collector). It reads the same settings as the app and needs the
/// same Data Protection keys to decrypt saved tokens. It refuses to start unless Collector:Mode is
/// Standalone, so it and an API in InProcess mode can never both collect. Returns 0 when stopped, 1 on errors.
/// </summary>
public static class CollectorCommand
{
    public const string Name = "collector";

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });
        var configuration = builder.Configuration;
        var mode = configuration[$"{CollectorOptions.SectionName}:{nameof(CollectorOptions.Mode)}"] ?? CollectorModes.InProcess;
        if (mode != CollectorModes.Standalone)
        {
            await errors.WriteLineAsync(
                $"Collector:Mode must be Standalone to run the collector on its own (it is {mode}). " +
                "Set Collector:Mode=Standalone here and Collector:Mode=Disabled for the API, so only one of them collects.");
            return 1;
        }

        var services = builder.Services;
        services.AddAdoPulseDatabase(configuration);
        services.AddHostedService<DatabaseStartupCheck>();
        services.AddAdoPulseDataProtection(configuration);
        ApiHost.AddAdoClients(services, configuration);
        services.AddAdoPulseCollector(configuration, runInBackground: true);

        try
        {
            using var host = builder.Build();
            await host.StartAsync(cancellationToken);
            await output.WriteLineAsync("Collector running. Stop it with Ctrl+C or by stopping the service.");
            await host.WaitForShutdownAsync(cancellationToken);
            await host.StopAsync(CancellationToken.None);
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (OptionsValidationException error)
        {
            foreach (var failure in error.Failures)
            {
                await errors.WriteLineAsync(failure);
            }
            return 1;
        }
        catch (InvalidOperationException error) when (error.Message.Contains("migrate", StringComparison.Ordinal))
        {
            await errors.WriteLineAsync(error.Message);
            return 1;
        }
        catch (Exception error)
        {
            // The type only: provider and connection messages can include server names.
            await errors.WriteLineAsync($"The collector could not start ({error.GetType().Name}). Check the database and Data Protection settings.");
            return 1;
        }
    }
}
