using AdoPulse.Api.Auth;
using AdoPulse.Api.Database;
using AdoPulse.Api.Endpoints;
using AdoPulse.Api.Health;
using AdoPulse.Api.Security;

if (args is [MigrateCommand.Name, ..])
{
    return await MigrateCommand.RunAsync(args[1..], Console.Out, Console.Error, CancellationToken.None);
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAdoPulseDatabase(builder.Configuration);
builder.Services.AddHostedService<DatabaseStartupCheck>();
builder.Services.AddHostedService<RetentionBackgroundService>();

builder.Services.AddAdoPulseAuth(builder.Configuration);
builder.Services.AddAdoPulseRateLimiting(builder.Configuration);
builder.Services.AddAdoPulseHealthChecks();
// Errors are ProblemDetails; outside Development they carry no exception details.
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseSecurityHeaders(app.Environment);
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapMeEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point, public so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
