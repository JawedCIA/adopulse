using System.Text;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// The content of an attachment (F-045), made on request from its name and id, never stored. Its first bytes fit
/// its name (a PNG signature for .png, %PDF- for .pdf, a ZIP signature for .xlsx and .zip, text for the rest),
/// except for about 3% of files, chosen by id, that are deliberately disguised: a Windows executable named as text
/// (.txt, .log, .trx) or a ZIP archive named as an image or document (.png, .pdf). At most <see cref="MaxServed"/>
/// bytes are served, whatever the attachment's size.
/// </summary>
public static class AttachmentContent
{
    public const int MaxServed = 64 * 1024;

    /// <summary>Whether this attachment's content does not fit its name (about 3% of files).</summary>
    public static bool IsDisguised(WorkItemAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        var bytes = attachment.FileId.ToByteArray();
        return (bytes[0] ^ bytes[7]) % 33 == 0;
    }

    public static byte[] For(WorkItemAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        var extension = Path.GetExtension(attachment.Name).ToLowerInvariant();
        var length = (int)Math.Clamp(attachment.Size, 16, MaxServed);
        var text = extension is ".txt" or ".log" or ".trx";
        byte[] head = IsDisguised(attachment)
            ? text ? [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00] : [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]
            : extension switch
            {
                ".png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
                ".pdf" => [.. "%PDF-1.7\n"u8],
                ".xlsx" or ".zip" => [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00],
                _ => [.. Encoding.UTF8.GetBytes($"{attachment.Name} attached as mock content.\n")],
            };
        var body = new byte[length];
        var random = new SimulationRandom(BitConverter.ToInt64(attachment.FileId.ToByteArray(), 0));
        var filler = !IsDisguised(attachment) && head.All(b => b is >= 0x20 or 0x0A);
        for (var index = 0; index < body.Length; index++)
        {
            // Text files stay text throughout; binary ones get any bytes.
            body[index] = filler ? (byte)"abcdefghij klmnop\n"[random.Next(18)] : (byte)random.Next(256);
        }
        head.AsSpan(0, Math.Min(head.Length, body.Length)).CopyTo(body);
        return body;
    }
}
