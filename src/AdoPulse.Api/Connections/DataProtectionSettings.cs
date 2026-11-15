namespace AdoPulse.Api.Connections;

/// <summary>
/// Section DataProtection. Keys live in <see cref="KeysPath"/> and are encrypted at rest: with the
/// certificate at <see cref="CertificatePath"/> (PFX) when set, otherwise with DPAPI on Windows.
/// Outside Development, unprotected keys fail startup.
/// </summary>
public sealed class DataProtectionSettings
{
    public const string SectionName = "DataProtection";

    public string? KeysPath { get; set; } = "data/keys";

    public string? CertificatePath { get; set; }

    /// <summary>Optional PFX password. Supply it through configuration such as an environment variable, never a committed file.</summary>
    public string? CertificatePassword { get; set; }
}
