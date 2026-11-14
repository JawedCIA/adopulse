using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Tests.Auth;

[Trait("Category", "Integration")]
public sealed class AuthenticationTests(MockAdoFactory factory) : IClassFixture<MockAdoFactory>
{
    private const string ProjectsUrl = "/DefaultCollection/_apis/projects?api-version=7.0";

    [Fact]
    public async Task Request_without_credentials_gets_401_with_www_authenticate()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProjectsUrl, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Basic", challenge.Scheme);
    }

    [Fact]
    public async Task Wrong_pat_gets_401()
    {
        using var client = factory.CreateAuthenticatedClient(pat: "not-the-configured-pat");

        using var response = await client.GetAsync(ProjectsUrl, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("Basic", "!!!not-base64!!!")]
    [InlineData("Basic", "bm8tY29sb24taGVyZQ==")] // "no-colon-here"
    [InlineData("Basic", "")]
    [InlineData("Bearer", "example-pat-for-tests-only")]
    public async Task Malformed_or_unsupported_authorization_gets_401(string scheme, string parameter)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProjectsUrl);
        request.Headers.TryAddWithoutValidation("Authorization", $"{scheme} {parameter}".Trim());

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("someone")]
    [InlineData("domain\\user")]
    public async Task Configured_pat_succeeds_whatever_the_username(string username)
    {
        using var client = factory.CreateAuthenticatedClient(username);

        using var response = await client.GetAsync(ProjectsUrl, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void Mock_refuses_to_start_without_a_pat()
    {
        using var unconfigured = new MockAdoFactoryWithoutPat();

        var error = Assert.Throws<OptionsValidationException>(() => unconfigured.CreateClient());

        Assert.Contains("MockAdo:Pat", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Committed_configuration_contains_no_pat()
    {
        var root = typeof(AuthenticationTests).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;

        var settings = Directory.EnumerateFiles(Path.Combine(root, "src/AdoPulse.MockAdo"), "appsettings*.json");

        Assert.All(settings, file =>
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain("\"Pat\"", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"AdminKey\"", text, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Basic_header_helper_matches_the_ado_format()
    {
        var header = MockAdoFactory.BasicHeader("", "pat");

        Assert.Equal(new AuthenticationHeaderValue("Basic", "OnBhdA=="), header);
    }
}
