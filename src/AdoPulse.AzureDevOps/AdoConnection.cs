namespace AdoPulse.AzureDevOps;

/// <summary>How the client signs in to Azure DevOps.</summary>
public enum AdoAuthMode
{
    /// <summary>A personal access token, sent as Basic with an empty username.</summary>
    Pat,

    /// <summary>A Windows account and its password, offered only to Negotiate (Kerberos, NTLM fallback).</summary>
    WindowsCredentials,

    /// <summary>The app's own Windows identity, offered only to Negotiate.</summary>
    Integrated,
}

/// <summary>
/// One Azure DevOps target as the client needs it. The secret is held in memory only for the
/// client's lifetime and is never part of <see cref="ToString"/>.
/// </summary>
public sealed record AdoConnection
{
    private readonly Uri _baseUrl = null!;

    /// <summary>The server or organization URL. A trailing slash is added if missing, so relative paths resolve under it.</summary>
    public required Uri BaseUrl
    {
        get => _baseUrl;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _baseUrl = value.AbsoluteUri.EndsWith('/') ? value : new Uri(value.AbsoluteUri + "/");
        }
    }

    public required AdoAuthMode AuthMode { get; init; }

    /// <summary>DOMAIN\user or user@domain, for <see cref="AdoAuthMode.WindowsCredentials"/> only.</summary>
    public string? Username { get; init; }

    /// <summary>The PAT or the Windows password. Never printed.</summary>
    public string? Secret { get; init; }

    /// <summary>A PEM file of extra CA certificates to trust for this connection only.</summary>
    public string? TrustedCaBundlePath { get; init; }

    public string ApiVersion { get; init; } = "7.0";

    public override string ToString() => $"AdoConnection {{ BaseUrl = {BaseUrl}, AuthMode = {AuthMode}, Username = {Username} }}";
}
