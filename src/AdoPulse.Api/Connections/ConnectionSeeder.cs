using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Connections;

/// <summary>
/// Creates each Connections:Seed profile whose name does not exist yet; existing profiles are never
/// changed. An invalid seed stops startup and names the entry and fields, never the secret. New profiles are handed to
/// <see cref="SeededConnectionCheck"/>, which checks each once (F-075).
/// Registered after the database startup check, so it runs on a current schema.
/// </summary>
public sealed class ConnectionSeeder(IServiceScopeFactory scopes, IOptions<ConnectionSeedOptions> options, SeededConnections created) : IHostedService
{
    public const string Actor = "configuration";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var seeds = options.Value.Seed;
        for (var index = 0; index < seeds.Count; index++)
        {
            var seed = seeds[index];
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
            var name = seed.Name?.Trim() ?? "";
            var existing = await db.ConnectionProfiles.Select(profile => profile.Name).ToListAsync(cancellationToken);
            if (name.Length > 0 && existing.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var request = new ConnectionRequest(seed.Name, seed.Kind, seed.BaseUrl, [.. seed.Collections], seed.ApiVersion,
                seed.AuthMode, seed.Secret, ClearSecret: false, seed.TrustedCaBundlePath, Version: null, seed.Username);
            var outcome = await scope.ServiceProvider.GetRequiredService<ConnectionService>()
                .CreateAsync(request, Actor, clientIp: null, cancellationToken);
            if (outcome.Errors is { } errors)
            {
                var problems = string.Join("; ", errors.Select(error => $"{error.Key}: {string.Join(" ", error.Value)}"));
                throw new InvalidOperationException($"Connections:Seed:{index} is invalid. {problems}");
            }
            // F-075: SeededConnectionCheck runs its capability check once, in the background.
            created.Add(outcome.Profile!.Id);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
