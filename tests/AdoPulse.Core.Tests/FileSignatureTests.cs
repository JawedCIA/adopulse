using System.Text;
using AdoPulse.Core.Files;

namespace AdoPulse.Core.Tests;

/// <summary>F-045 criterion 1: the real type of a file from its first bytes, and whether its name fits.</summary>
public sealed class FileSignatureTests
{
    private static byte[] Bytes(params int[] values) => [.. values.Select(value => (byte)value)];

    private static byte[] Padded(byte[] head, int length = 64) => [.. head, .. new byte[Math.Max(0, length - head.Length)]];

    public static TheoryData<byte[], string> Signatures => new()
    {
        { Padded(Bytes(0x4D, 0x5A, 0x90, 0x00)), FileTypes.WindowsExecutable },
        { Padded(Bytes(0x7F, 0x45, 0x4C, 0x46, 0x02)), FileTypes.LinuxExecutable },
        { Padded(Bytes(0xCF, 0xFA, 0xED, 0xFE)), FileTypes.MacExecutable },
        { Padded(Bytes(0xCE, 0xFA, 0xED, 0xFE)), FileTypes.MacExecutable },
        { Padded(Bytes(0xFE, 0xED, 0xFA, 0xCF)), FileTypes.MacExecutable },
        { Padded(Bytes(0xFE, 0xED, 0xFA, 0xCE)), FileTypes.MacExecutable },
        { Padded(Bytes(0x50, 0x4B, 0x03, 0x04)), FileTypes.Zip },
        { Padded(Bytes(0x50, 0x4B, 0x05, 0x06)), FileTypes.Zip },
        { Padded(Bytes(0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)), FileTypes.SevenZip },
        { Padded(Bytes(0x52, 0x61, 0x72, 0x21, 0x1A, 0x07)), FileTypes.Rar },
        { Padded(Bytes(0x1F, 0x8B, 0x08)), FileTypes.Gzip },
        { Padded("%PDF-1.7\n"u8.ToArray()), FileTypes.Pdf },
        { Padded(Bytes(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)), FileTypes.Png },
        { Padded(Bytes(0xFF, 0xD8, 0xFF, 0xE0)), FileTypes.Jpeg },
        { Padded("GIF89a"u8.ToArray()), FileTypes.Gif },
        { Padded(Bytes(0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1)), FileTypes.OleDocument },
        { "#!/bin/sh\necho hi\n"u8.ToArray(), FileTypes.Script },
        { "Build started at 09:00\r\n\tStep 1: restore ✓\n"u8.ToArray(), FileTypes.Text },
        { Encoding.UTF8.GetPreamble().Concat("{\"a\":1}"u8.ToArray()).ToArray(), FileTypes.Text },
        { Bytes(0x00, 0x01, 0x02, 0x03, 0x10, 0x11), FileTypes.Unknown },
        // Printable text with one escape character is not text.
        { "Build log"u8.ToArray().Concat(Bytes(0x1B)).Concat("[31m red"u8.ToArray()).ToArray(), FileTypes.Unknown },
        { Array.Empty<byte>(), FileTypes.Unknown },
    };

    [Theory]
    [MemberData(nameof(Signatures))]
    public void Detects_the_real_type_from_the_first_bytes(byte[] start, string expected)
    {
        Assert.Equal(expected, FileSignature.Detect(start));
    }

    [Fact]
    public void Text_cut_in_the_middle_of_a_character_is_still_text()
    {
        var text = Encoding.UTF8.GetBytes(new string('é', 300));

        Assert.Equal(FileTypes.Text, FileSignature.Detect(text.AsSpan(0, 511)));
    }

    [Theory]
    [InlineData("screenshot.png", FileTypes.Png)]
    [InlineData("Photo.JPG", FileTypes.Jpeg)]
    [InlineData("Book1.xlsx", FileTypes.Zip)]
    [InlineData("report.doc", FileTypes.OleDocument)]
    [InlineData("setup.msi", FileTypes.OleDocument)]
    [InlineData("tool.exe", FileTypes.WindowsExecutable)]
    [InlineData("build.log", FileTypes.Text)]
    [InlineData("test-results.trx", FileTypes.Text)]
    [InlineData("deploy.sh", FileTypes.Script)]
    [InlineData("deploy.sh", FileTypes.Text)]
    [InlineData("data.bin", FileTypes.WindowsExecutable)]
    [InlineData("notes", FileTypes.LinuxExecutable)]
    [InlineData("diagram.png", FileTypes.Unknown)]
    [InlineData("archive.tar.gz", FileTypes.Gzip)]
    public void A_name_that_fits_its_content_is_not_flagged(string name, string type)
    {
        Assert.Null(FileSignature.Mismatch(name, type));
    }

    [Theory]
    [InlineData("repro-steps.txt", FileTypes.WindowsExecutable, "Named .txt, but the content is a Windows executable.")]
    [InlineData("build.log", FileTypes.LinuxExecutable, "Named .log, but the content is a Linux executable.")]
    [InlineData("diagram.png", FileTypes.Zip, "Named .png, but the content is a ZIP archive.")]
    [InlineData("design-notes.pdf", FileTypes.MacExecutable, "Named .pdf, but the content is a macOS executable.")]
    [InlineData("Book1.xlsx", FileTypes.Rar, "Named .xlsx, but the content is a RAR archive.")]
    [InlineData("readme.txt", FileTypes.Script, "Named .txt, but the content is a script.")]
    [InlineData("screenshot.png", FileTypes.Text, "Named .png, but the content is text.")]
    [InlineData("notes.txt", FileTypes.OleDocument, "Named .txt, but the content is an older Office document or installer.")]
    [InlineData("notes.TXT . ", FileTypes.WindowsExecutable, "Named .txt, but the content is a Windows executable.")]
    public void A_name_that_hides_its_content_is_flagged_with_a_plain_reason(string name, string type, string reason)
    {
        Assert.Equal(reason, FileSignature.Mismatch(name, type));
    }

    [Theory]
    [InlineData("weird.abc", FileTypes.WindowsExecutable)]
    [InlineData("weird.abc", FileTypes.Text)]
    public void An_extension_it_does_not_know_is_never_flagged(string name, string type)
    {
        Assert.Null(FileSignature.Mismatch(name, type));
    }

    [Fact]
    public void Every_type_has_a_readable_name()
    {
        Assert.All(FileTypes.All, type => Assert.False(string.IsNullOrEmpty(FileTypes.Describe(type))));
        Assert.Equal("Windows executable", FileTypes.Describe(FileTypes.WindowsExecutable));
    }
}
