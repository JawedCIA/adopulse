namespace AdoPulse.Api.Auth;

public static class AuthModes
{
    /// <summary>Windows Integrated auth (Kerberos, NTLM fallback) on IIS or Kestrel.</summary>
    public const string Negotiate = "Negotiate";

    /// <summary>A fixed development user. Refuses to start outside the Development environment.</summary>
    public const string DevelopmentLocal = "DevelopmentLocal";

    /// <summary>Username and password accounts stored by the app, with a session cookie (F-027).</summary>
    public const string LocalAccounts = "LocalAccounts";
}
