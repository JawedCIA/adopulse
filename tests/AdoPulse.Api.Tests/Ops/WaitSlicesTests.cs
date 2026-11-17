using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-031 criterion 2: wait percentiles per time slice.</summary>
public sealed class WaitSlicesTests
{
    private static readonly DateTimeOffset _now = new(2026, 11, 17, 9, 7, 30, TimeSpan.Zero);

    [Theory]
    [InlineData(new double[] { 42 }, 42, 42)]
    [InlineData(new double[] { 3, 1, 2 }, 2, 3)]
    [InlineData(new double[] { 4, 1, 3, 2 }, 2, 4)]
    [InlineData(new double[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160, 170, 180, 190, 200 }, 100, 190)]
    public void Percentiles_use_the_nearest_rank(double[] waits, double p50, double p95)
    {
        Assert.Equal(p50, WaitSlices.Percentile(waits, 50));
        Assert.Equal(p95, WaitSlices.Percentile(waits, 95));
    }

    [Theory]
    [InlineData("1h", 300, 12)]
    [InlineData("6h", 900, 24)]
    [InlineData("24h", 3600, 24)]
    [InlineData("7d", 21600, 28)]
    public void Each_range_has_its_slice_length_and_count(string range, int sliceSeconds, int count)
    {
        Assert.True(WaitSlices.TryGetRange(range, out var spec));

        var window = WaitSlices.Window(spec, _now);

        Assert.Equal(TimeSpan.FromSeconds(sliceSeconds), spec.Slice);
        Assert.Equal(count, spec.Count);
        Assert.Equal(spec.Slice * count, window.To - window.From);
    }

    [Fact]
    public void The_window_ends_with_the_slice_that_holds_now_aligned_to_the_clock()
    {
        WaitSlices.TryGetRange("1h", out var spec);

        var window = WaitSlices.Window(spec, _now);

        Assert.Equal(new DateTimeOffset(2026, 11, 17, 9, 10, 0, TimeSpan.Zero), window.To);
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 8, 10, 0, TimeSpan.Zero), window.From);
    }

    [Fact]
    public void Six_hour_slices_start_at_midnight_and_every_six_hours_utc()
    {
        WaitSlices.TryGetRange("7d", out var spec);

        var window = WaitSlices.Window(spec, _now);

        Assert.Equal(new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero), window.To);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2h")]
    [InlineData("24H")]
    [InlineData("1d")]
    public void Unknown_ranges_are_refused(string range) => Assert.False(WaitSlices.TryGetRange(range, out _));

    [Fact]
    public void Waits_fall_into_their_slice_and_empty_slices_have_no_percentiles()
    {
        WaitSlices.TryGetRange("1h", out var spec);
        var window = WaitSlices.Window(spec, _now);
        var first = window.From;

        var slices = WaitSlices.Build(spec, window,
        [
            (first, 10),                                  // the first instant belongs to the first slice
            (first.AddMinutes(4).AddSeconds(59), 30),
            (first.AddMinutes(5), 99),                    // the next slice starts here
            (window.To.AddMinutes(-1), 7),
        ]);

        Assert.Equal(12, slices.Count);
        Assert.Equal(first, slices[0].Start);
        Assert.Equal((2, 10d, 30d), (slices[0].Jobs, slices[0].P50Seconds, slices[0].P95Seconds));
        Assert.Equal((1, 99d, 99d), (slices[1].Jobs, slices[1].P50Seconds, slices[1].P95Seconds));
        Assert.Equal((0, (double?)null, (double?)null), (slices[2].Jobs, slices[2].P50Seconds, slices[2].P95Seconds));
        Assert.Equal((1, 7d), (slices[11].Jobs, slices[11].P50Seconds));
        Assert.Equal(first.AddMinutes(55), slices[11].Start);
    }

    [Fact]
    public void Waits_outside_the_window_are_ignored()
    {
        WaitSlices.TryGetRange("1h", out var spec);
        var window = WaitSlices.Window(spec, _now);

        var slices = WaitSlices.Build(spec, window, [(window.From.AddSeconds(-1), 5), (window.To, 5)]);

        Assert.All(slices, slice => Assert.Equal(0, slice.Jobs));
    }
}
