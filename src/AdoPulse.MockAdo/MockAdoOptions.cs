using System.ComponentModel.DataAnnotations;

namespace AdoPulse.MockAdo;

/// <summary>Configuration section <c>MockAdo</c>. Validated at startup, so a bad config fails fast.</summary>
public sealed class MockAdoOptions
{
    public const string SectionName = "MockAdo";

    /// <summary>
    /// The personal access token clients must send (Basic auth password). Never committed:
    /// set it through configuration, for example the <c>MockAdo__Pat</c> environment variable.
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage =
        "MockAdo:Pat is required. Set it through configuration, for example the MockAdo__Pat environment variable.")]
    [MinLength(16, ErrorMessage = "MockAdo:Pat must be at least 16 characters.")]
    public string Pat { get; set; } = "";

    /// <summary>
    /// Key for the /_mock control endpoints, sent in the X-Mock-Admin-Key header. Never committed:
    /// set it through configuration, for example the <c>MockAdo__AdminKey</c> environment variable.
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage =
        "MockAdo:AdminKey is required. Set it through configuration, for example the MockAdo__AdminKey environment variable.")]
    [MinLength(16, ErrorMessage = "MockAdo:AdminKey must be at least 16 characters.")]
    public string AdminKey { get; set; } = "";

    /// <summary>Scenario loaded at startup, by name from the shipped list (default, large, chaos).</summary>
    public string Scenario { get; set; } = "default";

    /// <summary>Collection names served by the mock, matched case-insensitively like ADO Server.</summary>
    [MinLength(1, ErrorMessage = "MockAdo:Collections must list at least one collection.")]
    public IList<string> Collections { get; } = [];
}
