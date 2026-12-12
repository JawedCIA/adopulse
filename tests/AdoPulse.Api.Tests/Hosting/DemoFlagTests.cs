namespace AdoPulse.Api.Tests.Hosting;

/// <summary>F-075: with Demo:Enabled the signed-in user is told the data comes from the simulated server.</summary>
[Trait("Category", "Integration")]
public sealed class DemoFlagTests
{
    private sealed record Me(string Name, bool Demo);

    private static async Task<Me> MeAsync(string? demo)
    {
        using var api = new TestApi(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "DevelopmentLocal",
            ["Auth:DevelopmentUser:Name"] = "dev-user",
            ["Demo:Enabled"] = demo,
        }, environment: "Development", testSignIn: false);
        using var client = api.Factory.CreateClient();
        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return System.Text.Json.JsonSerializer.Deserialize<Me>(body, System.Text.Json.JsonSerializerOptions.Web)!;
    }

    [Fact]
    public async Task The_current_user_says_demo_when_demo_mode_is_on()
    {
        Assert.True((await MeAsync("true")).Demo);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("yes")]
    public async Task The_current_user_says_not_demo_otherwise(string? demo)
    {
        Assert.False((await MeAsync(demo)).Demo);
    }
}
