namespace AdoPulse.Api.Auth;

/// <summary>Section Auth:Roles: groups granting each role.</summary>
public sealed class RoleGroups
{
    public IList<string> Viewer { get; } = [];

    public IList<string> Operator { get; } = [];

    public IList<string> Admin { get; } = [];
}
