using System.Net;

namespace AdoPulse.MockAdo.Tests.Protocol;

[Trait("Category", "Integration")]
public sealed class ErrorBodyTests(MockAdoFactory factory) : IClassFixture<MockAdoFactory>
{
    [Fact]
    public async Task Error_bodies_have_exactly_the_ado_fields()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/OtherCollection/_apis/projects?api-version=7.0", TestContext.Current.CancellationToken);

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("1", body.GetProperty("$id").GetString());
        Assert.Equal(0, body.GetProperty("errorCode").GetInt32());
        Assert.Equal(3000, body.GetProperty("eventId").GetInt32());
    }

    [Fact]
    public void Every_placeholder_type_key_is_listed_under_open_questions()
    {
        var root = typeof(ErrorBodyTests).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var errors = File.ReadAllText(Path.Combine(root, "src/AdoPulse.MockAdo/Protocol/AdoErrors.cs"));
        var docs = File.ReadAllText(Path.Combine(root, "docs/MOCK-ADO.md"));
        var openQuestions = docs[docs.IndexOf("## Open questions", StringComparison.Ordinal)..];

        var typeKeys = System.Text.RegularExpressions.Regex.Matches(errors, "\"(Placeholder\\w+)\"")
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToList();

        Assert.NotEmpty(typeKeys);
        Assert.All(typeKeys, typeKey => Assert.Contains($"`{typeKey}`", openQuestions, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unexpected_exception_returns_ado_500_without_details()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(MockAdoFactory.ThrowPath, TestContext.Current.CancellationToken);

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.InternalServerError);
        var text = body.GetRawText();
        Assert.DoesNotContain("secret internal detail", text, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", text, StringComparison.Ordinal);
        Assert.DoesNotContain("internal\\\\path", text, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", text, StringComparison.Ordinal);
    }
}
