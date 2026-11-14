using AdoPulse.MockAdo.Auth;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Tests.Auth;

public sealed class PatValidatorTests
{
    private readonly PatValidator _validator =
        new(Options.Create(new MockAdoOptions { Pat = MockAdoFactory.TestPat }));

    [Fact]
    public void Accepts_the_configured_pat()
    {
        Assert.True(_validator.IsValid(MockAdoFactory.TestPat));
    }

    [Theory]
    [InlineData("")]
    [InlineData("example-pat-for-tests-onl")]
    [InlineData("example-pat-for-tests-only ")]
    [InlineData("EXAMPLE-PAT-FOR-TESTS-ONLY")]
    public void Rejects_any_other_value(string candidate)
    {
        Assert.False(_validator.IsValid(candidate));
    }

    [Fact]
    public void Compares_with_fixed_time_equality_over_hashes()
    {
        // Timing cannot be measured reliably in a unit test, so this pins the implementation:
        // hashing first hides the length, FixedTimeEquals hides where the bytes differ.
        var source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src/AdoPulse.MockAdo/Auth/PatValidator.cs"));

        Assert.Contains("SHA256.HashData", source, StringComparison.Ordinal);
        Assert.Contains("CryptographicOperations.FixedTimeEquals", source, StringComparison.Ordinal);
        Assert.DoesNotContain("==", source, StringComparison.Ordinal);
    }

    private static string RepositoryRoot() =>
        typeof(PatValidatorTests).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
}
