using AdoPulse.Api.Audit;
using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Security;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Environments;

/// <summary>One environment name: its tier, its default tier, whether an Admin set it, and how many environments use it.</summary>
public sealed record EnvironmentTierName(string Name, string Tier, string DefaultTier, bool Set, int Environments);

/// <summary>GET /api/admin/environments/tiers (F-068).</summary>
public sealed record EnvironmentTiersResponse(Guid ConnectionId, string Version, IReadOnlyList<string> Tiers, IReadOnlyList<EnvironmentTierName> Names);

public sealed record EnvironmentTierChange(string? Name, string? Tier);

/// <summary>PUT /api/admin/environments/tiers: the tier of each name to set; names left out return to their default.</summary>
public sealed record EnvironmentTiersRequest(string? Version, IReadOnlyList<EnvironmentTierChange>? Names);

/// <summary>Environment tiers (F-068): Admins map environment names to tiers.</summary>
public static class TierEndpoints
{
    public static IEndpointRouteBuilder MapTierEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/environments").RequireAuthorization(AppPolicies.Admin).WithTags("Environments");

        admin.MapGet("/tiers", async Task<Results<Ok<EnvironmentTiersResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AdoPulseDbContext db, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await ListAsync(db, target.Profile!, cancellationToken));
            })
            .WithName("GetEnvironmentTiers")
            .WithSummary("Admin only: every environment name seen (YAML environments and classic stages) with its tier, its default, and the version to send back with a change.");

        admin.MapPut("/tiers", async Task<Results<Ok<EnvironmentTiersResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, EnvironmentTiersRequest request, HttpContext context, AdoPulseDbContext db, AuditWriter audit,
                TimeProvider time, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                var profile = target.Profile!;
                var current = await ListAsync(db, profile, cancellationToken);
                if (!string.Equals(request.Version, current.Version, StringComparison.OrdinalIgnoreCase))
                {
                    return TypedResults.Problem(title: "Changed by someone else",
                        detail: "The environment tiers were changed after you loaded them. Reload and try again.", statusCode: StatusCodes.Status409Conflict);
                }
                var known = current.Names.ToDictionary(name => EnvironmentTiers.Key(name.Name));
                var chosen = new Dictionary<string, (EnvironmentTierName Name, string Tier)>();
                foreach (var change in request.Names ?? [])
                {
                    if (change.Tier is null || !EnvironmentTiers.All.Contains(change.Tier))
                    {
                        return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                        {
                            ["names"] = [$"Choose a tier: {string.Join(", ", EnvironmentTiers.All)}."],
                        });
                    }
                    if (change.Name is null || !known.TryGetValue(EnvironmentTiers.Key(change.Name), out var name))
                    {
                        return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                        {
                            ["names"] = ["Set tiers only for names from the list: one of them was never seen in this connection."],
                        });
                    }
                    chosen[EnvironmentTiers.Key(name.Name)] = (name, change.Tier);
                }
                // Only changes from the default are kept.
                var changes = chosen.Where(entry => entry.Value.Tier != entry.Value.Name.DefaultTier).ToList();

                await db.EnvironmentTierOverrides.Where(change => change.ProfileId == profile.Id).ExecuteDeleteAsync(cancellationToken);
                db.EnvironmentTierOverrides.AddRange(changes.Select(entry => new EnvironmentTierOverride
                {
                    ProfileId = profile.Id,
                    NameKey = Truncate(entry.Key, 256),
                    Name = Truncate(entry.Value.Name.Name, 256),
                    Tier = entry.Value.Tier,
                }));
                var actor = context.User.Identity?.Name ?? "unknown";
                var set = await db.EnvironmentTierSets.SingleOrDefaultAsync(candidate => candidate.ProfileId == profile.Id, cancellationToken);
                if (set is null)
                {
                    set = new EnvironmentTierSet { ProfileId = profile.Id, UpdatedBy = actor };
                    db.EnvironmentTierSets.Add(set);
                }
                set.Version = Guid.NewGuid();
                set.UpdatedAt = time.GetUtcNow();
                set.UpdatedBy = Truncate(actor, 256);
                audit.Add(actor, context.Connection.RemoteIpAddress?.ToString(), "environmentTiers.update", "connection", profile.Id.ToString(),
                    changes.Count == 0 ? "all default" : string.Join(", ", changes.Select(entry => $"{entry.Value.Name.Name}: {entry.Value.Tier}")));
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(await ListAsync(db, profile, cancellationToken));
            })
            .RequireAntiforgeryHeader()
            .WithName("PutEnvironmentTiers")
            .WithSummary("Admin only: sets the tier of environment names (names left out return to their default); refused with 409 when it changed since it was loaded.")
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private static async Task<EnvironmentTiersResponse> ListAsync(AdoPulseDbContext db, ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var scans = await db.EnvironmentScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id)
            .Select(scan => scan.Environment)
            .ToListAsync(cancellationToken);
        var changes = await db.EnvironmentTierOverrides.AsNoTracking().Where(change => change.ProfileId == profile.Id).ToListAsync(cancellationToken);
        var set = await db.EnvironmentTierSets.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.ProfileId == profile.Id, cancellationToken);
        var byKey = changes.ToDictionary(change => change.NameKey);

        var names = scans.GroupBy(EnvironmentTiers.Key)
            .Select(group =>
            {
                // The most used spelling; on a tie, the first in ordinal order.
                var name = group.GroupBy(spelling => spelling, StringComparer.Ordinal)
                    .OrderByDescending(spelling => spelling.Count()).ThenBy(spelling => spelling.Key, StringComparer.Ordinal).First().Key;
                var defaultTier = EnvironmentTiers.DefaultOf(name);
                return byKey.TryGetValue(group.Key, out var change)
                    ? new EnvironmentTierName(name, change.Tier, defaultTier, true, group.Count())
                    : new EnvironmentTierName(name, defaultTier, defaultTier, false, group.Count());
            })
            .ToList();
        // A changed name whose environments are all gone stays listed, so it can be set back.
        names.AddRange(changes.Where(change => !names.Any(name => EnvironmentTiers.Key(name.Name) == change.NameKey))
            .Select(change => new EnvironmentTierName(change.Name, change.Tier, EnvironmentTiers.DefaultOf(change.Name), true, 0)));
        return new EnvironmentTiersResponse(profile.Id, (set?.Version ?? Guid.Empty).ToString(), EnvironmentTiers.All,
            [.. names.OrderBy(name => name.Name, StringComparer.OrdinalIgnoreCase)]);
    }
}
