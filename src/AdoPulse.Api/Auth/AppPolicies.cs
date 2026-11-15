namespace AdoPulse.Api.Auth;

/// <summary>Authorization policy names. Every endpoint names one explicitly.</summary>
public static class AppPolicies
{
    public const string Viewer = "Viewer";
    public const string Operator = "Operator";
    public const string Admin = "Admin";
}
