using System.Text.Unicode;

namespace AdoPulse.Core.Files;

/// <summary>
/// The real type of a file from its first bytes (F-045), and whether its name fits. Binary formats start with a
/// fixed signature ("magic bytes"); a file that has none is text when its bytes are UTF-8 without control
/// characters, a script when it starts with <c>#!</c>, and unknown otherwise. This is an integrity check, not a
/// virus scanner: it cannot see inside archives or encrypted content, and a script saved as text reads as text.
/// </summary>
public static class FileSignature
{
    /// <summary>How many leading bytes are enough to tell the types apart.</summary>
    public const int BytesNeeded = 512;

    private static readonly (byte[] Signature, string Type)[] _signatures =
    [
        ([0x4D, 0x5A], FileTypes.WindowsExecutable),
        ([0x7F, 0x45, 0x4C, 0x46], FileTypes.LinuxExecutable),
        ([0xCF, 0xFA, 0xED, 0xFE], FileTypes.MacExecutable),
        ([0xCE, 0xFA, 0xED, 0xFE], FileTypes.MacExecutable),
        ([0xFE, 0xED, 0xFA, 0xCF], FileTypes.MacExecutable),
        ([0xFE, 0xED, 0xFA, 0xCE], FileTypes.MacExecutable),
        ([0x50, 0x4B, 0x03, 0x04], FileTypes.Zip),
        ([0x50, 0x4B, 0x05, 0x06], FileTypes.Zip),
        ([0x50, 0x4B, 0x07, 0x08], FileTypes.Zip),
        ([0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C], FileTypes.SevenZip),
        ([0x52, 0x61, 0x72, 0x21, 0x1A, 0x07], FileTypes.Rar),
        ([0x1F, 0x8B], FileTypes.Gzip),
        ("%PDF-"u8.ToArray(), FileTypes.Pdf),
        ([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], FileTypes.Png),
        ([0xFF, 0xD8, 0xFF], FileTypes.Jpeg),
        ("GIF87a"u8.ToArray(), FileTypes.Gif),
        ("GIF89a"u8.ToArray(), FileTypes.Gif),
        ([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1], FileTypes.OleDocument),
    ];

    /// <summary>The types a file name's extension may hold. An extension not listed is never flagged.</summary>
    private static readonly Dictionary<string, string[]> _expected = Build(
        (FileTypes.Png, ["png"]),
        (FileTypes.Jpeg, ["jpg", "jpeg", "jpe", "jfif"]),
        (FileTypes.Gif, ["gif"]),
        (FileTypes.Pdf, ["pdf"]),
        (FileTypes.Zip, ["zip", "docx", "docm", "xlsx", "xlsm", "pptx", "pptm", "jar", "war", "ear", "apk", "ipa", "nupkg", "vsix",
            "odt", "ods", "odp", "whl", "xpi", "epub", "kmz"]),
        (FileTypes.SevenZip, ["7z"]),
        (FileTypes.Rar, ["rar"]),
        (FileTypes.Gzip, ["gz", "tgz"]),
        (FileTypes.OleDocument, ["doc", "xls", "ppt", "msi", "msg", "vsd", "pub", "mpp"]),
        (FileTypes.WindowsExecutable, ["exe", "dll", "sys", "scr", "com", "cpl", "ocx", "efi", "drv"]),
        (FileTypes.LinuxExecutable, ["so", "elf", "ko"]),
        (FileTypes.MacExecutable, ["dylib"]),
        (FileTypes.Script, ["sh", "bash", "zsh", "ksh", "py", "pl", "rb", "ps1", "psm1", "bat", "cmd"]),
        (FileTypes.Text, ["sh", "bash", "zsh", "ksh", "py", "pl", "rb", "ps1", "psm1", "bat", "cmd",
            "txt", "log", "csv", "tsv", "json", "xml", "trx", "md", "yml", "yaml", "html", "htm", "ini", "cfg", "conf", "config",
            "cs", "js", "ts", "tsx", "sql", "svg", "css", "properties", "toml", "rtf"]));

    /// <summary>The real type of a file from its first bytes (<see cref="BytesNeeded"/> are enough).</summary>
    public static string Detect(ReadOnlySpan<byte> start)
    {
        if (start.IsEmpty)
        {
            return FileTypes.Unknown;
        }
        foreach (var (signature, type) in _signatures)
        {
            if (start.StartsWith(signature))
            {
                return type;
            }
        }
        if (start.StartsWith("#!"u8))
        {
            return FileTypes.Script;
        }
        return IsText(start) ? FileTypes.Text : FileTypes.Unknown;
    }

    /// <summary>
    /// Why the file's name does not fit its real type ("Named .txt, but the content is a Windows executable."), or
    /// null when it fits, the type is unknown, or the extension is not one AdoPulse knows.
    /// </summary>
    public static string? Mismatch(string fileName, string type)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        // Windows drops trailing spaces and dots from a name, so "tool.exe ." is an .exe file.
        var extension = Path.GetExtension(fileName.TrimEnd(' ', '.')).TrimStart('.').ToLowerInvariant();
        if (type == FileTypes.Unknown || extension.Length == 0 || !_expected.TryGetValue(extension, out var allowed) || allowed.Contains(type))
        {
            return null;
        }
        return $"Named .{extension}, but the content is {Article(type)}{FileTypes.Describe(type)}.";
    }

    private static string Article(string type) => type switch
    {
        FileTypes.Text => "",
        FileTypes.Unknown => "",
        FileTypes.OleDocument => "an ",
        _ => "a ",
    };

    /// <summary>UTF-8 (or UTF-16 with a byte order mark) with no control characters but tab, line breaks, and form feed.</summary>
    private static bool IsText(ReadOnlySpan<byte> start)
    {
        if (start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || start.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return true;
        }
        if (start.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            start = start[3..];
        }
        // The read may stop in the middle of a character: up to three trailing bytes may be an unfinished one.
        for (var cut = 0; cut <= 3 && cut <= start.Length; cut++)
        {
            var body = start[..^cut];
            if (Utf8.IsValid(body))
            {
                foreach (var b in body)
                {
                    if (b < 0x20 && b is not (0x09 or 0x0A or 0x0D or 0x0C))
                    {
                        return false;
                    }
                    if (b == 0x7F)
                    {
                        return false;
                    }
                }
                return true;
            }
        }
        return false;
    }

    private static Dictionary<string, string[]> Build(params (string Type, string[] Extensions)[] entries)
    {
        var map = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (type, extensions) in entries)
        {
            foreach (var extension in extensions)
            {
                map[extension] = map.TryGetValue(extension, out var known) ? [.. known, type] : [type];
            }
        }
        return map;
    }
}
