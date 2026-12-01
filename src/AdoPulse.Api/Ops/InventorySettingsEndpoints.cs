using AdoPulse.Api.Audit;
using AdoPulse.Api.Auth;
using AdoPulse.Api.Security;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>The inventory's Admin setting (F-076): how many commits in 6 months make a team project active.</summary>
public sealed record InventorySettingsResponse(int ActiveCommitThreshold, string Version);

public sealed record InventorySettingsRequest(string? Version, int? ActiveCommitThreshold);

/// <summary>GET and PUT /api/admin/inventory/settings (Admin): versioned, audited as inventorySettings.update.</summary>
public static class InventorySettingsEndpoints
{
    public const int MinimumThreshold = 1;
    public const int MaximumThreshold = 1000;

    public static IEndpointRouteBuilder MapInventorySettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/inventory").RequireAuthorization(AppPolicies.Admin).WithTags("Ops");

        admin.MapGet("/settings", async (AdoPulseDbContext db, CancellationToken cancellationToken) =>
                TypedResults.Ok(Describe(await db.InventorySettings.AsNoTracking().SingleOrDefaultAsync(row => row.Id == 1, cancellationToken))))
            .WithName("GetInventorySettings")
            .WithSummary("Admin only: how many commits in 6 months make a team project active (default 5), and the version to send back with a change.");

        admin.MapPut("/settings", async Task<Results<Ok<InventorySettingsResponse>, ValidationProblem, ProblemHttpResult>> (
                InventorySettingsRequest request, HttpContext context, AdoPulseDbContext db, AuditWriter audit, CancellationToken cancellationToken) =>
            {
                if (request.ActiveCommitThreshold is not { } threshold || threshold is < MinimumThreshold or > MaximumThreshold)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["activeCommitThreshold"] = [$"Use a whole number from {MinimumThreshold} to {MaximumThreshold}."],
                    });
                }
                var setting = await db.InventorySettings.SingleOrDefaultAsync(row => row.Id == 1, cancellationToken);
                var current = Describe(setting).Version;
                if (!string.Equals(request.Version, current, StringComparison.OrdinalIgnoreCase))
                {
                    return TypedResults.Problem(title: "Changed by someone else",
                        detail: "The inventory settings were changed after you loaded them. Reload and try again.", statusCode: StatusCodes.Status409Conflict);
                }
                if (setting is null)
                {
                    setting = new InventorySetting();
                    db.InventorySettings.Add(setting);
                }
                var before = setting.ActiveCommitThreshold;
                setting.ActiveCommitThreshold = threshold;
                setting.Version = Guid.NewGuid();
                var actor = context.User.Identity?.Name ?? "unknown";
                audit.Add(actor, context.Connection.RemoteIpAddress?.ToString(), "inventorySettings.update", "inventory", null,
                    $"activeCommitThreshold: {before} -> {threshold}");
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(Describe(setting));
            })
            .RequireAntiforgeryHeader()
            .WithName("PutInventorySettings")
            .WithSummary("Admin only: sets how many commits in 6 months make a team project active (1 to 1000); refused with 409 when it changed since it was loaded.")
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    /// <summary>The stored setting, or the default before anyone saved one (version empty, so the first save sends it).</summary>
    private static InventorySettingsResponse Describe(InventorySetting? setting) =>
        setting is null
            ? new InventorySettingsResponse(InventoryQueries.DefaultActiveCommitThreshold, Guid.Empty.ToString())
            : new InventorySettingsResponse(setting.ActiveCommitThreshold, setting.Version.ToString());
}
