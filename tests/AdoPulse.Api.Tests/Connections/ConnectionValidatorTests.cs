using AdoPulse.Api.Connections;

namespace AdoPulse.Api.Tests.Connections;

public sealed class ConnectionValidatorTests
{
    private static ConnectionRequest Valid(
        string? baseUrl = null, string authMode = "Pat", string? secret = "example-pat-value", string? username = null) => new(
        Name: "Prod ADO",
        Kind: "Server",
        BaseUrl: baseUrl ?? "https://ado.example.local/tfs",
        Collections: ["DefaultCollection"],
        ApiVersion: "7.0",
        AuthMode: authMode,
        Secret: secret,
        ClearSecret: false,
        TrustedCaBundlePath: null,
        Version: null,
        Username: username);

    [Theory]
    [InlineData(@"CONTOSO\svc-adopulse")]
    [InlineData("svc-adopulse@contoso.local")]
    [InlineData(@"CONTOSO.LOCAL\svc.adopulse")]
    public void Windows_credentials_with_a_domain_account_and_a_password_pass(string username)
    {
        Assert.Empty(Validate(Valid(authMode: "WindowsCredentials", secret: "a-domain-password", username: username)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("svc-adopulse")]
    [InlineData(@"\svc")]
    [InlineData(@"CONTOSO\")]
    [InlineData(@"A\B\C")]
    [InlineData("@contoso.local")]
    [InlineData("svc@")]
    [InlineData("svc @contoso.local")]
    public void Windows_credentials_need_a_DOMAIN_user_or_user_at_domain_username(string? username)
    {
        Assert.True(Validate(Valid(authMode: "WindowsCredentials", secret: "a-domain-password", username: username)).ContainsKey("username"));
    }

    [Fact]
    public void Windows_usernames_longer_than_256_characters_are_rejected()
    {
        var username = @"CONTOSO\" + new string('a', 249);

        Assert.True(Validate(Valid(authMode: "WindowsCredentials", secret: "a-domain-password", username: username)).ContainsKey("username"));
    }

    [Fact]
    public void Windows_credentials_need_a_password_unless_one_is_already_stored()
    {
        var request = Valid(authMode: "WindowsCredentials", secret: null, username: @"CONTOSO\svc");

        Assert.True(Validate(request).ContainsKey("secret"));
        Assert.Empty(Validate(request, hasStoredSecret: true));
    }

    [Theory]
    [InlineData("Pat", "example-pat-value")]
    [InlineData("Integrated", null)]
    public void Only_windows_credentials_take_a_username(string authMode, string? secret)
    {
        Assert.True(Validate(Valid(authMode: authMode, secret: secret, username: @"CONTOSO\svc")).ContainsKey("username"));
    }

    private static Dictionary<string, string[]> Validate(ConnectionRequest request, bool development = false, bool hasStoredSecret = false) =>
        ConnectionValidator.Validate(request, development, hasStoredSecret);

    [Fact]
    public void A_valid_profile_passes()
    {
        Assert.Empty(Validate(Valid()));
    }

    [Theory]
    [InlineData("ado.example.local")]
    [InlineData("/relative/path")]
    [InlineData("ftp://ado.example.local")]
    [InlineData("https://user:password@ado.example.local")]
    [InlineData("https://ado.example.local/?token=abc")]
    [InlineData("https://ado.example.local/#part")]
    [InlineData("http://ado.example.local")]
    [InlineData("")]
    public void Base_url_must_be_an_absolute_https_url_without_credentials_query_or_fragment(string baseUrl)
    {
        var errors = Validate(Valid(baseUrl));

        Assert.True(errors.ContainsKey("baseUrl"), $"'{baseUrl}' should be rejected.");
    }

    [Theory]
    [InlineData("http://localhost:5080", true, true)]
    [InlineData("http://127.0.0.1:5080", true, true)]
    [InlineData("http://localhost:5080", false, false)]
    [InlineData("http://ado.example.local", true, false)]
    public void Http_is_allowed_only_for_loopback_hosts_in_development(string baseUrl, bool development, bool allowed)
    {
        var errors = Validate(Valid(baseUrl), development);

        Assert.Equal(allowed, !errors.ContainsKey("baseUrl"));
    }

    [Theory]
    [InlineData("name", "")]
    [InlineData("kind", "Cloud")]
    [InlineData("apiVersion", "7.1")]
    [InlineData("authMode", "Entra")]
    public void Each_field_is_checked_and_reported_by_name(string field, string value)
    {
        var request = field switch
        {
            "name" => Valid() with { Name = value },
            "kind" => Valid() with { Kind = value },
            "apiVersion" => Valid() with { ApiVersion = value },
            _ => Valid() with { AuthMode = value },
        };

        var errors = Validate(request);

        Assert.True(errors.ContainsKey(field));
    }

    [Fact]
    public void Name_longer_than_100_characters_is_rejected()
    {
        Assert.True(Validate(Valid() with { Name = new string('a', 101) }).ContainsKey("name"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Default/Collection")]
    [InlineData(".hidden")]
    [InlineData("trailing.")]
    [InlineData("Same,same")]
    public void Collections_must_be_one_to_fifty_valid_unique_names(string commaSeparated)
    {
        var collections = commaSeparated.Split(',', StringSplitOptions.RemoveEmptyEntries);

        Assert.True(Validate(Valid() with { Collections = collections }).ContainsKey("collections"));
    }

    [Fact]
    public void More_than_fifty_collections_are_rejected()
    {
        var many = Enumerable.Range(1, 51).Select(i => $"Collection{i}").ToArray();

        Assert.True(Validate(Valid() with { Collections = many }).ContainsKey("collections"));
    }

    [Fact]
    public void Pat_mode_needs_a_secret_unless_one_is_already_stored()
    {
        Assert.True(Validate(Valid(secret: null)).ContainsKey("secret"));
        Assert.False(Validate(Valid(secret: null), hasStoredSecret: true).ContainsKey("secret"));
        Assert.True(Validate(Valid(secret: null) with { ClearSecret = true }, hasStoredSecret: true).ContainsKey("secret"));
    }

    [Fact]
    public void Integrated_mode_forbids_a_secret()
    {
        Assert.True(Validate(Valid(authMode: "Integrated", secret: "should-not-be-here")).ContainsKey("secret"));
        Assert.Empty(Validate(Valid(authMode: "Integrated", secret: null)));
    }

    [Fact]
    public void Error_messages_never_echo_the_secret()
    {
        var errors = Validate(Valid(baseUrl: "not a url", authMode: "Integrated", secret: "sentinel-secret-value"));

        Assert.DoesNotContain(errors.Values.SelectMany(messages => messages), message => message.Contains("sentinel-secret-value", StringComparison.Ordinal));
    }
}
