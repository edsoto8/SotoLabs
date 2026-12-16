using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class LineEndingServiceTests
{
    private readonly LineEndingService service = new();

    [Theory]
    [InlineData("", 0, 0, 0)]
    [InlineData("no breaks", 0, 0, 0)]
    [InlineData("a\r\nb\r\n", 2, 0, 0)]
    [InlineData("a\nb\n", 0, 2, 0)]
    [InlineData("a\rb\r", 0, 0, 2)]
    [InlineData("\r\r\n", 1, 0, 1)]
    [InlineData("\n\r", 0, 1, 1)]
    [InlineData("\r\n\n\r", 1, 1, 1)]
    [InlineData("\r", 0, 0, 1)]
    [InlineData("\r\n", 1, 0, 0)]
    public void Detect_counts_each_sequence(string text, int crlf, int lf, int cr)
    {
        Assert.Equal(new LineEndingInfo(crlf, lf, cr), service.Detect(text));
    }

    [Fact]
    public void Detect_ignores_unicode_separators_and_nel()
    {
        var info = service.Detect("a\u2028b\u2029c\u0085d\u000Be\u000Cf");
        Assert.Equal(0, info.Total);
        Assert.Null(info.Dominant);
        Assert.False(info.IsMixed);
    }

    [Theory]
    [InlineData("a\r\nb\nc", true, LineEnding.CrLf)]       // tie CRLF vs LF → CRLF
    [InlineData("a\r\nb\nc\nd", true, LineEnding.Lf)]
    [InlineData("a\rb\rc\r\nd", true, LineEnding.Cr)]
    [InlineData("a\rb\nc", true, LineEnding.Lf)]           // tie LF vs CR → LF
    [InlineData("a\r\nb\rc", true, LineEnding.CrLf)]       // tie CRLF vs CR → CRLF
    [InlineData("a\r\nb\r\n", false, LineEnding.CrLf)]
    [InlineData("a\nb", false, LineEnding.Lf)]
    [InlineData("a\rb", false, LineEnding.Cr)]
    public void Mixed_and_dominant(string text, bool mixed, LineEnding dominant)
    {
        var info = service.Detect(text);
        Assert.Equal(mixed, info.IsMixed);
        Assert.Equal(dominant, info.Dominant);
    }

    [Fact]
    public void Three_way_mix_is_mixed()
    {
        var info = service.Detect("1\r\n2\n3\r4\r\n");
        Assert.True(info.IsMixed);
        Assert.Equal(LineEnding.CrLf, info.Dominant);
        Assert.Equal(4, info.Total);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("abc", "abc")]
    [InlineData("a\r\nb", "a\nb")]
    [InlineData("a\rb", "a\nb")]
    [InlineData("a\nb", "a\nb")]
    [InlineData("\r\r\n\n\r", "\n\n\n\n")]
    [InlineData("end\r", "end\n")]
    [InlineData("\r\n", "\n")]
    public void Normalize_converts_crlf_and_cr_to_lf(string input, string expected)
    {
        Assert.Equal(expected, service.Normalize(input));
    }

    [Fact]
    public void Normalize_never_touches_unicode_line_separators()
    {
        var input = "a\u2028b\r\nc\u0085d\u2029e\rf\u000Bg\u000Ch";
        Assert.Equal("a\u2028b\nc\u0085d\u2029e\nf\u000Bg\u000Ch", service.Normalize(input));
    }

    [Fact]
    public void Normalize_returns_same_instance_when_no_cr()
    {
        var text = "a\nb\u2028c";
        Assert.Same(text, service.Normalize(text));
    }

    [Theory]
    [InlineData(LineEnding.CrLf, "a\r\nb\r\n\r\nc")]
    [InlineData(LineEnding.Lf, "a\nb\n\nc")]
    [InlineData(LineEnding.Cr, "a\rb\r\rc")]
    public void Convert_from_lf(LineEnding target, string expected)
    {
        Assert.Equal(expected, service.Convert("a\nb\n\nc", target));
    }

    [Theory]
    [InlineData(LineEnding.CrLf)]
    [InlineData(LineEnding.Lf)]
    [InlineData(LineEnding.Cr)]
    public void Convert_then_normalize_is_identity(LineEnding target)
    {
        var text = "x\n\ny\u2028z\u0085\n";
        Assert.Equal(text, service.Normalize(service.Convert(text, target)));
        Assert.Equal(target, service.Detect(service.Convert(text, target)).Dominant);
    }

    [Fact]
    public void Mixed_file_converted_to_dominant_differs_from_original()
    {
        // Documents the reason NotepadPage keeps OriginalMixedText for unchanged mixed files.
        var original = "a\r\nb\nc\r\n";
        var info = service.Detect(original);
        var resaved = service.Convert(service.Normalize(original), info.Dominant!.Value);
        Assert.Equal("a\r\nb\r\nc\r\n", resaved);
        Assert.NotEqual(original, resaved);
    }

    [Fact]
    public void Extension_names()
    {
        Assert.Equal("\r\n", LineEnding.CrLf.Sequence());
        Assert.Equal("Windows (CRLF)", LineEnding.CrLf.DisplayName());
        Assert.Equal("Unix (LF)", LineEnding.Lf.DisplayName());
        Assert.Equal("Macintosh (CR)", LineEnding.Cr.DisplayName());
        Assert.Equal("CR", LineEnding.Cr.ShortName());
        Assert.Throws<ArgumentOutOfRangeException>(() => ((LineEnding)9).Sequence());
    }
}
