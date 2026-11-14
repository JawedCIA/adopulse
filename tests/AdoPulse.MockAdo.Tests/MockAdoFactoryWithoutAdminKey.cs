namespace AdoPulse.MockAdo.Tests;

/// <summary>The mock with no admin key configured, which must refuse to start.</summary>
public sealed class MockAdoFactoryWithoutAdminKey : MockAdoFactory
{
    protected override string? AdminKey => null;
}
