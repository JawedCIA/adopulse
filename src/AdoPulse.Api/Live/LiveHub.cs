using AdoPulse.Api.Auth;
using AdoPulse.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Live;

/// <summary>
/// The live hub (F-026). A browser joins the group of the connection chosen in the header and is told,
/// with <see cref="DataChanged"/>, when a collector run for it finishes, so it can refetch what changed.
/// The hub sends no data itself: the browser reads it through the normal API endpoints.
/// </summary>
[Authorize(Policy = AppPolicies.Viewer)]
public sealed class LiveHub(AdoPulseDbContext db) : Hub
{
    public const string Path = "/hubs/live";

    /// <summary>The client method the server calls with a <see cref="LiveChange"/>.</summary>
    public const string DataChanged = "dataChanged";

    public static string GroupName(Guid connectionId) => $"connection:{connectionId:D}";

    /// <summary>Joins the group of an existing connection profile; an unknown id is refused.</summary>
    public async Task Join(Guid connectionId)
    {
        var exists = await db.ConnectionProfiles.AsNoTracking().AnyAsync(profile => profile.Id == connectionId, Context.ConnectionAborted);
        if (!exists)
        {
            throw new HubException("Unknown connection.");
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(connectionId), Context.ConnectionAborted);
    }

    public Task Leave(Guid connectionId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(connectionId), Context.ConnectionAborted);
}
