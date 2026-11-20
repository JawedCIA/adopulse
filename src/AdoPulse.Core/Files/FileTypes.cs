namespace AdoPulse.Core.Files;

/// <summary>The real types <see cref="FileSignature"/> can tell from a file's first bytes (F-045).</summary>
public static class FileTypes
{
    public const string WindowsExecutable = "windowsExecutable";
    public const string LinuxExecutable = "linuxExecutable";
    public const string MacExecutable = "macExecutable";
    public const string Zip = "zip";
    public const string SevenZip = "sevenZip";
    public const string Rar = "rar";
    public const string Gzip = "gzip";
    public const string Pdf = "pdf";
    public const string Png = "png";
    public const string Jpeg = "jpeg";
    public const string Gif = "gif";
    public const string OleDocument = "oleDocument";
    public const string Script = "script";
    public const string Text = "text";
    public const string Unknown = "unknown";

    public static readonly IReadOnlyList<string> All =
        [WindowsExecutable, LinuxExecutable, MacExecutable, Zip, SevenZip, Rar, Gzip, Pdf, Png, Jpeg, Gif, OleDocument, Script, Text, Unknown];

    private static readonly Dictionary<string, string> _names = new(StringComparer.Ordinal)
    {
        [WindowsExecutable] = "Windows executable",
        [LinuxExecutable] = "Linux executable",
        [MacExecutable] = "macOS executable",
        [Zip] = "ZIP archive",
        [SevenZip] = "7-Zip archive",
        [Rar] = "RAR archive",
        [Gzip] = "GZIP archive",
        [Pdf] = "PDF document",
        [Png] = "PNG image",
        [Jpeg] = "JPEG image",
        [Gif] = "GIF image",
        [OleDocument] = "older Office document or installer",
        [Script] = "script",
        [Text] = "text",
        [Unknown] = "unknown",
    };

    /// <summary>A readable name: "Windows executable", "ZIP archive", "text".</summary>
    public static string Describe(string type) => _names.GetValueOrDefault(type ?? "", "unknown");

    /// <summary>Executables and scripts: the types that can run.</summary>
    public static bool CanRun(string type) => type is WindowsExecutable or LinuxExecutable or MacExecutable or Script;
}
