namespace AdoPulse.Api.Auth;

/// <summary>Section Auth:DevelopmentUser: who DevelopmentLocal mode signs in as.</summary>
public sealed class DevelopmentUser
{
    public string Name { get; set; } = "developer";

    public IList<string> Roles { get; } = [];
}
