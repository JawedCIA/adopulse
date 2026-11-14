using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Tests.Protocol;

internal enum SampleBuildStatus
{
    NotStarted,
    InProgress,
    Completed,
}

internal sealed record SampleDto(SampleBuildStatus Status, DateTimeOffset QueueTime, DateTime FinishTime, string? Result);

[Trait("Category", "Integration")]
public sealed class JsonConventionTests(MockAdoFactory factory) : IClassFixture<MockAdoFactory>
{
    private string Serialize(object value) =>
        JsonSerializer.Serialize(value, factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions);

    [Fact]
    public void Properties_and_enums_serialize_as_camel_case()
    {
        var json = Serialize(new SampleDto(SampleBuildStatus.InProgress, DateTimeOffset.UnixEpoch, DateTime.UnixEpoch, null));

        Assert.Contains("\"status\":\"inProgress\"", json, StringComparison.Ordinal);
        Assert.Contains("\"queueTime\":", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Null_fields_are_written_as_null()
    {
        var json = Serialize(new SampleDto(SampleBuildStatus.Completed, DateTimeOffset.UnixEpoch, DateTime.UnixEpoch, null));

        Assert.Contains("\"result\":null", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Dates_serialize_as_iso_8601_utc_with_z()
    {
        var queued = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2));
        var finished = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        var json = Serialize(new SampleDto(SampleBuildStatus.Completed, queued, finished, "succeeded"));

        Assert.Contains("\"queueTime\":\"2026-01-02T01:04:05Z\"", json, StringComparison.Ordinal);
        Assert.Contains("\"finishTime\":\"2026-01-02T03:04:05Z\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Fractional_seconds_are_kept_without_trailing_zeros()
    {
        var queued = new DateTimeOffset(2026, 1, 2, 3, 4, 5, 120, TimeSpan.Zero);

        var json = Serialize(new SampleDto(SampleBuildStatus.Completed, queued, DateTime.UnixEpoch, null));

        Assert.Contains("\"queueTime\":\"2026-01-02T03:04:05.12Z\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Enums_and_dates_read_back_from_ado_json()
    {
        var options = factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;

        var dto = JsonSerializer.Deserialize<SampleDto>(
            """{"status":"inProgress","queueTime":"2026-01-02T03:04:05.12Z","finishTime":"2026-01-02T03:04:05Z","result":null}""",
            options)!;

        Assert.Equal(SampleBuildStatus.InProgress, dto.Status);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, 120, TimeSpan.Zero), dto.QueueTime);
    }
}
