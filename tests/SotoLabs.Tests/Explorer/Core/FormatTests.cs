using System.Globalization;
using System.Text.RegularExpressions;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Core;

public sealed class FormatTests : IDisposable
{
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;

    public FormatTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    public void Dispose() => CultureInfo.CurrentCulture = culture;

    [Theory]
    [InlineData(null, "")]
    [InlineData(-1L, "")]
    [InlineData(0L, "0 bytes")]
    [InlineData(1L, "1 byte")]
    [InlineData(999L, "999 bytes")]
    [InlineData(1023L, "1,023 bytes")]
    [InlineData(1024L, "1.00 KB")]
    [InlineData(1536L, "1.50 KB")]
    [InlineData(10L * 1024, "10.0 KB")]
    [InlineData(100L * 1024, "100 KB")]
    [InlineData(1024L * 1024, "1.00 MB")]
    [InlineData(5L * 1024 * 1024 * 1024, "5.00 GB")]
    [InlineData(1024L * 1024 * 1024 * 1024, "1.00 TB")]
    [InlineData(1024L * 1024 * 1024 * 1024 * 1024, "1,024 TB")]
    [InlineData(long.MaxValue, "8,388,608 TB")]
    public void Size_uses_binary_units(long? bytes, string expected) => Assert.Equal(expected, Format.Size(bytes));

    [Fact]
    public void Size_never_uses_more_than_three_significant_digits_before_rounding()
    {
        for (long b = 1024; b < 1L << 40; b = b * 3 + 7)
        {
            Assert.Matches(new Regex(@"^\d{1,3}(\.\d{1,2})? (KB|MB|GB|TB)$|^1,0\d\d (KB|MB|GB|TB)$"), Format.Size(b));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(-5L)]
    public void Missing_dates_are_blank_or_not_available(long? ms)
    {
        Assert.Equal("", Format.Date(ms));
        Assert.Equal("Not available", Format.DateLong(ms));
    }

    [Fact]
    public void Dates_have_a_fixed_shape()
    {
        const long ms = 1_765_000_000_000;
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}$", Format.Date(ms));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \([+-]\d{2}:\d{2}\)$", Format.DateLong(ms));
        Assert.StartsWith(Format.Date(ms), Format.DateLong(ms));
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(59, "just now")]
    [InlineData(60, "1 min ago")]
    [InlineData(3599, "59 min ago")]
    [InlineData(3600, "1 h ago")]
    [InlineData(86399, "23 h ago")]
    [InlineData(86400, "1 day ago")]
    [InlineData(2 * 86400 - 1, "1 day ago")]
    [InlineData(2 * 86400, "2 days ago")]
    [InlineData(14 * 86400 - 1, "13 days ago")]
    public void Ago_is_relative_to_the_given_clock(long secondsAgo, string expected)
    {
        const long now = 1_765_000_000_000;
        Assert.Equal(expected, Format.Ago(now - secondsAgo * 1000, now));
    }

    [Fact]
    public void Old_and_future_times_show_the_date()
    {
        const long now = 1_765_000_000_000;
        var old = now - 14L * 86400 * 1000;
        Assert.Equal(Format.Date(old), Format.Ago(old, now));
        Assert.Equal(Format.Date(now + 60_000), Format.Ago(now + 60_000, now));
    }

    [Theory]
    [InlineData(0, "file", null, "0 files")]
    [InlineData(1, "file", null, "1 file")]
    [InlineData(2, "file", null, "2 files")]
    [InlineData(2, "entry", "entries", "2 entries")]
    [InlineData(12345, "item", null, "12,345 items")]
    public void Count_pluralizes(int n, string singular, string? plural, string expected) =>
        Assert.Equal(expected, Format.Count(n, singular, plural));
}
