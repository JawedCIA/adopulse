using System.Net;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-045: Attachments - Get (api-version 7.0) serves content whose first bytes fit each attachment's name, apart
/// from a few deliberately disguised files (an executable named .txt or .log, an archive named .png).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AttachmentContentTests : WorkItemApiTestBase
{
    private IEnumerable<WorkItemAttachment> Attachments => Store.Items.SelectMany(item => item.Attachments);

    private async Task<byte[]> ContentAsync(Guid id)
    {
        using var response = await GetAsync($"{Collection}/wit/attachments/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
    }

    private static bool StartsWith(byte[] bytes, params byte[] prefix) => bytes.AsSpan().StartsWith(prefix);

    [Fact]
    public async Task Content_starts_the_way_its_name_says_unless_the_file_is_disguised()
    {
        foreach (var attachment in Attachments.Where(candidate => !AttachmentContent.IsDisguised(candidate)).Take(40))
        {
            var bytes = await ContentAsync(attachment.FileId);
            Assert.True(bytes.Length is > 0 and <= AttachmentContent.MaxServed);
            var fits = Path.GetExtension(attachment.Name) switch
            {
                ".png" => StartsWith(bytes, 0x89, 0x50, 0x4E, 0x47),
                ".pdf" => StartsWith(bytes, "%PDF-"u8.ToArray()),
                ".xlsx" or ".zip" => StartsWith(bytes, 0x50, 0x4B, 0x03, 0x04),
                _ => bytes.Take(64).All(b => b is >= 0x20 or 0x09 or 0x0A or 0x0D),
            };
            Assert.True(fits, $"{attachment.Name} starts with {Convert.ToHexString(bytes.AsSpan(0, Math.Min(8, bytes.Length)))}");
        }
    }

    [Fact]
    public async Task A_few_files_are_disguised_executables_or_archives_and_read_the_same_every_time()
    {
        var disguised = Attachments.Where(AttachmentContent.IsDisguised).ToList();

        Assert.NotEmpty(disguised);
        Assert.InRange(disguised.Count, 1, Math.Max(1, Attachments.Count() / 10));
        var first = disguised[0];
        var bytes = await ContentAsync(first.FileId);
        Assert.True(StartsWith(bytes, 0x4D, 0x5A) || StartsWith(bytes, 0x50, 0x4B, 0x03, 0x04));
        Assert.Equal(bytes, await ContentAsync(first.FileId));
    }

    [Fact]
    public async Task An_unknown_attachment_is_404()
    {
        using var response = await GetAsync($"{Collection}/wit/attachments/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
