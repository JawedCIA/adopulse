using System.Text.RegularExpressions;

namespace AdoPulse.Api.Connections;

/// <summary>
/// Field rules for a connection profile. Errors are keyed by the request's JSON field names and never
/// echo the secret. Collection names follow a conservative character set (an open question in
/// docs/MOCK-ADO.md) rather than guessing Microsoft's exact rules.
/// </summary>
public static partial class ConnectionValidator
{
    public const int MaxNameLength = 100;
    public const int MaxCollections = 50;
    public const int MaxSecretLength = 1024;
    public const int MaxCaPathLength = 1024;

    private static readonly string[] _kinds = ["Server", "Services"];
    private static readonly string[] _apiVersions = ["7.0"];

    public static Dictionary<string, string[]> Validate(ConnectionRequest request, bool isDevelopment, bool hasStoredSecret)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list))
            {
                errors[field] = list = [];
            }
            list.Add(message);
        }

        var name = request.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            Add("name", "Enter a name.");
        }
        else if (name.Length > MaxNameLength)
        {
            Add("name", $"Use at most {MaxNameLength} characters.");
        }

        if (!_kinds.Contains(request.Kind, StringComparer.Ordinal))
        {
            Add("kind", "Choose Server or Services.");
        }

        if (BaseUrlProblem(request.BaseUrl, isDevelopment) is { } urlProblem)
        {
            Add("baseUrl", urlProblem);
        }

        if (CollectionsProblem(request.Collections) is { } collectionsProblem)
        {
            Add("collections", collectionsProblem);
        }

        if (!_apiVersions.Contains(request.ApiVersion, StringComparer.Ordinal))
        {
            Add("apiVersion", "Use 7.0. Version 7.1 (Azure DevOps Services) arrives with F-062.");
        }

        var secret = request.Secret ?? "";
        switch (request.AuthMode)
        {
            case "Pat":
                if (secret.Length == 0 && (!hasStoredSecret || request.ClearSecret))
                {
                    Add("secret", "Personal access token authentication needs a token.");
                }
                break;
            case "WindowsCredentials":
                if (WindowsUsernameProblem(request.Username) is { } usernameProblem)
                {
                    Add("username", usernameProblem);
                }
                if (secret.Length == 0 && (!hasStoredSecret || request.ClearSecret))
                {
                    Add("secret", "A Windows account needs its password.");
                }
                break;
            case "Integrated":
                if (secret.Length > 0)
                {
                    Add("secret", "Integrated authentication uses the app's Windows identity; remove the token.");
                }
                break;
            default:
                Add("authMode", "Choose Pat, WindowsCredentials, or Integrated. Entra ID arrives with F-062.");
                break;
        }
        if (request.AuthMode is "Pat" or "Integrated" && !string.IsNullOrEmpty(request.Username))
        {
            Add("username", "Only a Windows username and password connection takes a username.");
        }
        if (secret.Length > MaxSecretLength)
        {
            Add("secret", $"Use at most {MaxSecretLength} characters.");
        }

        if (request.TrustedCaBundlePath is { Length: > 0 } caPath
            && (caPath.Length > MaxCaPathLength || !Path.IsPathFullyQualified(caPath)))
        {
            Add("trustedCaBundlePath", "Use a full path to a PEM file, or leave it empty.");
        }

        return errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>The URL as stored: trimmed, without a trailing slash.</summary>
    public static string NormalizeBaseUrl(string baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return baseUrl.Trim().TrimEnd('/');
    }

    private static string? BaseUrlProblem(string? value, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var url)
            || url.Scheme is not ("https" or "http") || string.IsNullOrEmpty(url.Host))
        {
            return "Enter a full URL such as https://ado.example.local/tfs.";
        }
        if (url.UserInfo.Length > 0)
        {
            return "Do not put credentials in the URL; use the authentication fields.";
        }
        if (url.Query.Length > 0 || url.Fragment.Length > 0)
        {
            return "Remove the query string or fragment from the URL.";
        }
        if (url.Scheme == "http" && !(isDevelopment && url.IsLoopback))
        {
            return "Use https. Plain http is allowed only for a local mock (localhost) in the Development environment.";
        }
        return null;
    }

    private static string? CollectionsProblem(IReadOnlyList<string>? collections)
    {
        if (collections is null || collections.Count == 0)
        {
            return "Add at least one collection.";
        }
        if (collections.Count > MaxCollections)
        {
            return $"Use at most {MaxCollections} collections.";
        }
        if (collections.Any(collection => collection is null || !CollectionName().IsMatch(collection)))
        {
            return "Collection names use letters, digits, spaces, '-', '_', and '.', up to 64 characters, and do not start or end with '.'.";
        }
        if (collections.Distinct(StringComparer.OrdinalIgnoreCase).Count() != collections.Count)
        {
            return "List each collection once.";
        }
        return null;
    }

    [GeneratedRegex(@"^(?!\.)[A-Za-z0-9 _.\-]{1,64}(?<!\.)$")]
    private static partial Regex CollectionName();

    public const int MaxUsernameLength = 256;

    private static string? WindowsUsernameProblem(string? username) =>
        username is { Length: > 0 and <= MaxUsernameLength } && (DownLevelLogon().IsMatch(username) || UserPrincipalName().IsMatch(username))
            ? null
            : @"Enter the account as DOMAIN\user or user@domain (at most 256 characters).";

    // DOMAIN\user: a NetBIOS or DNS domain name, one backslash, and an account name.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-]*\\[A-Za-z0-9._$\-]+$")]
    private static partial Regex DownLevelLogon();

    // user@domain: an account name, one @, and a DNS domain name.
    [GeneratedRegex(@"^[A-Za-z0-9._$\-]+@[A-Za-z0-9][A-Za-z0-9.\-]*$")]
    private static partial Regex UserPrincipalName();
}
