using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.UnitTests.Domain;

public class ZurichTimestampTests
{
    [Fact]
    public void Accepts_winter_time_with_CET_offset()
    {
        var ts = ZurichTimestamp.Create(Zurich.At(2026, 12, 4, 8, 1, 1), "timeapi.io");

        Assert.Equal(Zurich.At(2026, 12, 4, 8, 1, 1), ts.Value);
        Assert.Equal(TimeSpan.FromHours(1), ts.Value.Offset);
        Assert.Equal("timeapi.io", ts.Source);
    }

    [Fact]
    public void Accepts_summer_time_with_CEST_offset()
    {
        var ts = ZurichTimestamp.Create(Zurich.At(2026, 7, 15, 8, 0, 2), "timeapi.io");

        Assert.Equal(TimeSpan.FromHours(2), ts.Value.Offset);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-5)]
    public void Rejects_offsets_that_are_never_used_in_Zurich(int offsetHours)
    {
        Assert.Throws<ArgumentException>(() => ZurichTimestamp.Create(Zurich.At(2026, 12, 4, 8, 0, offsetHours), "p"));
    }

    [Fact]
    public void Rejects_summer_offset_in_winter()
    {
        Assert.Throws<ArgumentException>(() => ZurichTimestamp.Create(Zurich.At(2026, 12, 4, 8, 0, 2), "p"));
    }

    [Fact]
    public void Rejects_winter_offset_in_summer()
    {
        Assert.Throws<ArgumentException>(() => ZurichTimestamp.Create(Zurich.At(2026, 7, 15, 8, 0, 1), "p"));
    }

    [Fact]
    public void Rejects_local_time_that_does_not_exist_when_clocks_spring_forward()
    {
        // 2027-03-28 02:30 doesn't exist in Zurich (02:00 → 03:00). As +01:00 it is 01:30Z, when Zurich is already +02:00.
        Assert.Throws<ArgumentException>(() => ZurichTimestamp.Create(Zurich.At(2027, 3, 28, 2, 30, 1), "p"));
    }

    [Fact]
    public void Accepts_both_occurrences_of_the_repeated_hour_when_clocks_fall_back_as_distinct_instants()
    {
        // 2026-10-25 02:30 happens twice in Zurich: first at +02:00, then at +01:00.
        var first = ZurichTimestamp.Create(Zurich.At(2026, 10, 25, 2, 30, 2), "p");
        var second = ZurichTimestamp.Create(Zurich.At(2026, 10, 25, 2, 30, 1), "p");

        Assert.Equal(TimeSpan.FromHours(1), second.Value - first.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Requires_a_source(string source)
    {
        Assert.Throws<ArgumentException>(() => ZurichTimestamp.Create(Zurich.At(2026, 12, 4, 8, 0, 1), source));
    }

    [Fact]
    public void Rejects_overlong_source()
    {
        var source = new string('x', ZurichTimestamp.SourceMaxLength + 1);

        Assert.Throws<ArgumentException>(() => ZurichTimestamp.Create(Zurich.At(2026, 12, 4, 8, 0, 1), source));
    }
}
