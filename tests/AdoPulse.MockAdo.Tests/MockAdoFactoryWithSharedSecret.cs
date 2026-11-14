namespace AdoPulse.MockAdo.Tests;

/// <summary>The mock with the admin key set to the PAT, which must refuse to start.</summary>
public sealed class MockAdoFactoryWithSharedSecret : MockAdoFactory
{
    protected override string? AdminKey => TestPat;
}
