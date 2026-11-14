using AdoPulse.Api.Database;

if (args is [MigrateCommand.Name, ..])
{
    return await MigrateCommand.RunAsync(args[1..], Console.Out, Console.Error, CancellationToken.None);
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAdoPulseDatabase(builder.Configuration);
builder.Services.AddHostedService<DatabaseStartupCheck>();
builder.Services.AddHostedService<RetentionBackgroundService>();

var app = builder.Build();

await app.RunAsync();
return 0;

/// <summary>Entry point, public so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
