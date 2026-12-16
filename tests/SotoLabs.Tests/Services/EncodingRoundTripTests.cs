using System.Text;
using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

/// <summary>
/// Byte-level open → edit-buffer → save round trips. The pipeline mirrors NotepadPage:
/// decode, detect the dominant line ending, normalize to LF (what the textarea holds), convert
/// back with the detected ending and encode with the detected encoding / OmitBom flag.
/// </summary>
public class EncodingRoundTripTests
{
    private readonly EncodingService encodings = new();
    private readonly LineEndingService lineEndings = new();

    public enum FileKind { Utf8, Utf8Bom, Utf16LeBom, Utf16LeNoBom, Utf16BeBom, Utf16BeNoBom }

    /// <summary>Bodies use "{0}" as the line-break placeholder.</summary>
    public static readonly string[] Bodies =
    [
        "",
        "Hello",
        "Hello{0}World",
        "Hello{0}World{0}",
        "{0}",
        "{0}{0}{0}",
        "line1{0}{0}line3{0}",
        "\tindented{0}trailing spaces   {0}  ",
        "日本語のテキスト{0}中文字符{0}한국어 텍스트",
        "Emoji 😀👍🏽 👨‍👩‍👧‍👦{0}flags 🇺🇸🇯🇵{0}",
        "Combining e\u0301 a\u0308 n\u0303 Z\u0335\u0321a\u0337{0}precomposed é",
        "RTL שלום עולם{0}مرحبا بالعالم{0}\u202Eoverride\u202C",
        "Separators\u2028line\u2029para\u0085nel{0}kept",
        "Math 𝔘𝔫𝔦𝔠𝔬𝔡𝔢 \U0010FFFD{0}BMP edge \uFFFD \uFFFF \uFEFF mid",
    ];

    public static IEnumerable<object[]> Cases()
    {
        foreach (var kind in Enum.GetValues<FileKind>())
        foreach (var ending in Enum.GetValues<LineEnding>())
        for (var i = 0; i < Bodies.Length; i++)
        {
            yield return [kind, ending, i];
        }
    }

    private static byte[] BuildBytes(FileKind kind, string text)
    {
        // Independent reference encoders from the BCL (not the service under test).
        return kind switch
        {
            FileKind.Utf8 => new UTF8Encoding(false, true).GetBytes(text),
            FileKind.Utf8Bom => [0xEF, 0xBB, 0xBF, .. new UTF8Encoding(false, true).GetBytes(text)],
            FileKind.Utf16LeBom => [0xFF, 0xFE, .. new UnicodeEncoding(false, false, true).GetBytes(text)],
            FileKind.Utf16LeNoBom => new UnicodeEncoding(false, false, true).GetBytes(text),
            FileKind.Utf16BeBom => [0xFE, 0xFF, .. new UnicodeEncoding(true, false, true).GetBytes(text)],
            FileKind.Utf16BeNoBom => new UnicodeEncoding(true, false, true).GetBytes(text),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static (TextEncoding Encoding, bool OmitBom) Expected(FileKind kind) => kind switch
    {
        FileKind.Utf8 => (TextEncoding.Utf8, false),
        FileKind.Utf8Bom => (TextEncoding.Utf8Bom, false),
        FileKind.Utf16LeBom => (TextEncoding.Utf16Le, false),
        FileKind.Utf16LeNoBom => (TextEncoding.Utf16Le, true),
        FileKind.Utf16BeBom => (TextEncoding.Utf16Be, false),
        FileKind.Utf16BeNoBom => (TextEncoding.Utf16Be, true),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private byte[] Save(DecodedText decoded)
    {
        var info = lineEndings.Detect(decoded.Text);
        var normalized = lineEndings.Normalize(decoded.Text);
        var output = lineEndings.Convert(normalized, info.Dominant ?? LineEnding.CrLf);
        return encodings.Encode(output, decoded.Encoding, decoded.OmitBom);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Unicode_files_round_trip_byte_for_byte(FileKind kind, LineEnding ending, int bodyIndex)
    {
        var template = Bodies[bodyIndex];
        var text = string.Format(template, ending.Sequence());
        var bytes = BuildBytes(kind, text);
        var (expectedEncoding, expectedOmitBom) = Expected(kind);

        // BOM-less UTF-16 is only auto-detectable for mostly-Latin text; otherwise the user
        // picks the encoding ("Reopen with encoding"), which is DecodeAs.
        var isAscii = text.All(c => c < 0x80);
        var bomlessUtf16 = kind is FileKind.Utf16LeNoBom or FileKind.Utf16BeNoBom;
        var autoDetect = !bomlessUtf16 || (isAscii && bytes.Length >= 4);
        var decoded = autoDetect ? encodings.DecodeAuto(bytes) : encodings.DecodeAs(bytes, expectedEncoding);

        Assert.False(decoded.HasDecodingErrors);
        Assert.False(decoded.LooksBinary);
        Assert.Equal(text, decoded.Text);
        if (bytes.Length > 0)
        {
            Assert.Equal(expectedEncoding, decoded.Encoding);
            Assert.Equal(expectedOmitBom, decoded.OmitBom);
        }

        var info = lineEndings.Detect(decoded.Text);
        Assert.False(info.IsMixed);
        if (template.Contains("{0}")) Assert.Equal(ending, info.Dominant);
        else Assert.Null(info.Dominant);

        // The editor buffer is LF-only and keeps U+2028 / U+2029 / U+0085.
        var normalized = lineEndings.Normalize(decoded.Text);
        Assert.Equal(string.Format(template, "\n"), normalized);

        Assert.Equal(bytes, Save(decoded));
    }

    [Theory]
    [InlineData(new byte[0], TextEncoding.Utf8)]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF }, TextEncoding.Utf8Bom)]
    [InlineData(new byte[] { 0xFF, 0xFE }, TextEncoding.Utf16Le)]
    [InlineData(new byte[] { 0xFE, 0xFF }, TextEncoding.Utf16Be)]
    public void Empty_files_and_bom_only_files_round_trip(byte[] bytes, TextEncoding expected)
    {
        var decoded = encodings.DecodeAuto(bytes);
        Assert.Equal("", decoded.Text);
        Assert.Equal(expected, decoded.Encoding);
        Assert.False(decoded.OmitBom);
        Assert.Equal(bytes, Save(decoded));
    }

    [Fact]
    public void Empty_file_uses_the_default_encoding()
    {
        var decoded = encodings.DecodeAuto([], TextEncoding.Windows1252);
        Assert.Equal(TextEncoding.Windows1252, decoded.Encoding);
        Assert.Empty(encodings.Encode(decoded.Text, decoded.Encoding, decoded.OmitBom));
    }

    [Fact]
    public void Utf8_bom_followed_by_a_second_bom_keeps_the_second_one()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, (byte)'a'];
        var decoded = encodings.DecodeAuto(bytes);
        Assert.Equal(TextEncoding.Utf8Bom, decoded.Encoding);
        Assert.Equal("\uFEFFa", decoded.Text);
        Assert.Equal(bytes, Save(decoded));
    }

    // ---------------- Windows-1252 ----------------

    [Fact]
    public void All_256_ansi_byte_values_round_trip_exactly()
    {
        var bytes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        var decoded = encodings.DecodeAuto(bytes);

        Assert.Equal(TextEncoding.Windows1252, decoded.Encoding);
        Assert.False(decoded.HasDecodingErrors);
        Assert.True(decoded.LooksBinary); // contains NUL
        Assert.Equal(256, decoded.Text.Length);
        Assert.Equal(bytes, encodings.Encode(decoded.Text, TextEncoding.Windows1252));
        Assert.Null(encodings.FindUnrepresentable(decoded.Text, TextEncoding.Windows1252));
    }

    [Theory]
    [InlineData(LineEnding.CrLf)]
    [InlineData(LineEnding.Lf)]
    [InlineData(LineEnding.Cr)]
    public void All_non_newline_ansi_bytes_round_trip_through_the_line_ending_pipeline(LineEnding ending)
    {
        var eol = Encoding.ASCII.GetBytes(ending.Sequence());
        var payload = Enumerable.Range(1, 255).Where(i => i is not 0x0A and not 0x0D).Select(i => (byte)i).ToArray();
        var bytes = new List<byte>();
        for (var i = 0; i < payload.Length; i++)
        {
            bytes.Add(payload[i]);
            if (i % 16 == 15) bytes.AddRange(eol);
        }

        var input = bytes.ToArray();
        var decoded = encodings.DecodeAuto(input);
        Assert.Equal(TextEncoding.Windows1252, decoded.Encoding);
        Assert.False(lineEndings.Detect(decoded.Text).IsMixed);
        Assert.Equal(ending, lineEndings.Detect(decoded.Text).Dominant);
        Assert.Equal(input, Save(decoded));
    }

    [Theory]
    [InlineData(LineEnding.CrLf)]
    [InlineData(LineEnding.Lf)]
    [InlineData(LineEnding.Cr)]
    public void Typical_ansi_text_round_trips(LineEnding ending)
    {
        var eol = ending.Sequence();
        // "café", curly quotes (0x93/0x94), euro (0x80), en dash (0x96), "naïve", no trailing newline.
        var bytes = Concat("caf", new byte[] { 0xE9 }, eol, new byte[] { 0x93 }, "quoted", new byte[] { 0x94 }, eol, new byte[] { 0x80 }, " 5 ", new byte[] { 0x96 }, " 6", eol, "na", new byte[] { 0xEF }, "ve");
        var decoded = encodings.DecodeAuto(bytes);

        Assert.Equal(TextEncoding.Windows1252, decoded.Encoding);
        Assert.Equal($"café{eol}“quoted”{eol}€ 5 – 6{eol}naïve", decoded.Text);
        Assert.Equal(bytes, Save(decoded));
    }

    [Fact]
    public void Ansi_table_matches_the_platform_code_page_for_defined_bytes()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var reference = Encoding.GetEncoding(1252);
        byte[] undefined = [0x81, 0x8D, 0x8F, 0x90, 0x9D];
        for (var b = 0; b < 256; b++)
        {
            var decoded = encodings.DecodeAs([(byte)b], TextEncoding.Windows1252).Text;
            if (undefined.Contains((byte)b))
            {
                // WHATWG: the undefined bytes map to the C1 control with the same value.
                Assert.Equal(((char)b).ToString(), decoded);
            }
            else
            {
                Assert.Equal(reference.GetString([(byte)b]), decoded);
            }
        }
    }

    [Theory]
    [InlineData(0x80, '\u20AC')]
    [InlineData(0x81, '\u0081')]
    [InlineData(0x8D, '\u008D')]
    [InlineData(0x8F, '\u008F')]
    [InlineData(0x90, '\u0090')]
    [InlineData(0x9D, '\u009D')]
    [InlineData(0x9F, '\u0178')]
    [InlineData(0xA0, '\u00A0')]
    [InlineData(0xFF, '\u00FF')]
    public void Ansi_high_bytes_map_to_expected_characters_and_back(int b, char expected)
    {
        var decoded = encodings.DecodeAs([(byte)b], TextEncoding.Windows1252);
        Assert.Equal(expected.ToString(), decoded.Text);
        Assert.Equal([(byte)b], encodings.Encode(decoded.Text, TextEncoding.Windows1252));
    }

    // ---------------- Invalid UTF-8 ----------------

    public static IEnumerable<object[]> InvalidUtf8() =>
    [
        [new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9 }],                    // Latin-1 é
        [new byte[] { (byte)'a', (byte)'b', (byte)'c', 0xE6, 0x97 }],              // truncated 3-byte sequence
        [new byte[] { 0xC0, 0xAF, (byte)'x' }],                                    // overlong '/'
        [new byte[] { 0xED, 0xA0, 0x80, (byte)'\r', (byte)'\n', (byte)'z' }],      // encoded surrogate + CRLF
        [new byte[] { 0x81, 0x8D, 0x8F, 0x90, 0x9D, (byte)'\n' }],                 // undefined ANSI bytes
        [new byte[] { 0xF5, 0x80, 0x80, 0x80 }],                                   // beyond U+10FFFF
        [Encoding.UTF8.GetBytes("日本語\r\nvalid until the end").Append((byte)0xFF).ToArray()],
    ];

    [Theory]
    [MemberData(nameof(InvalidUtf8))]
    public void Invalid_utf8_falls_back_to_ansi_and_round_trips_exactly(byte[] bytes)
    {
        var decoded = encodings.DecodeAuto(bytes);

        Assert.Equal(TextEncoding.Windows1252, decoded.Encoding);
        Assert.False(decoded.HasDecodingErrors);
        Assert.DoesNotContain('\uFFFD', decoded.Text);
        Assert.Equal(bytes, Save(decoded));
    }

    [Theory]
    [MemberData(nameof(InvalidUtf8))]
    public void DecodeAs_utf8_on_invalid_bytes_reports_decoding_errors(byte[] bytes)
    {
        var decoded = encodings.DecodeAs(bytes, TextEncoding.Utf8);

        Assert.Equal(TextEncoding.Utf8, decoded.Encoding);
        Assert.True(decoded.HasDecodingErrors);
        Assert.Contains('\uFFFD', decoded.Text);
    }

    [Fact]
    public void DecodeAs_utf8_with_bom_and_invalid_body_reports_errors_and_keeps_bom()
    {
        var decoded = encodings.DecodeAs([0xEF, 0xBB, 0xBF, (byte)'a', 0xFF], TextEncoding.Utf8);
        Assert.Equal(TextEncoding.Utf8Bom, decoded.Encoding);
        Assert.True(decoded.HasDecodingErrors);
        Assert.Equal("a\uFFFD", decoded.Text);
    }

    // ---------------- Unpaired surrogates in UTF-16 ----------------

    // Indexed so xUnit does not collapse cases whose lone surrogates serialize identically.
    private static readonly string[] SurrogateTextValues =
    [
        "\uD800",
        "\uDC00",
        "x\uD83Dy\uDFFFz",
        "reversed \uDE00\uD83D pair",
        "ok 😀 then lone \uD83D at end\uD83D",
        "\uDBFF\uDBFF\uDFFF\uDFFF",
    ];

    public static IEnumerable<object[]> SurrogateTexts() => SurrogateTextValues.Select((_, i) => new object[] { i });

    [Theory]
    [MemberData(nameof(SurrogateTexts))]
    public void Unpaired_surrogates_survive_utf16_round_trip(int index)
    {
        var text = SurrogateTextValues[index];
        foreach (var bigEndian in new[] { false, true })
        {
            var body = ManualUtf16(text, bigEndian);
            byte[] withBom = [.. (bigEndian ? new byte[] { 0xFE, 0xFF } : new byte[] { 0xFF, 0xFE }), .. body];
            var encoding = bigEndian ? TextEncoding.Utf16Be : TextEncoding.Utf16Le;

            var auto = encodings.DecodeAuto(withBom);
            Assert.Equal(encoding, auto.Encoding);
            Assert.Equal(text, auto.Text);
            Assert.False(auto.HasDecodingErrors);
            Assert.Equal(withBom, Save(auto));
            Assert.Null(encodings.FindUnrepresentable(auto.Text, encoding));

            var bomless = encodings.DecodeAs(body, encoding);
            Assert.True(bomless.OmitBom);
            Assert.Equal(text, bomless.Text);
            Assert.Equal(body, Save(bomless));
        }
    }

    [Fact]
    public void Random_utf16_code_units_round_trip_exactly()
    {
        var random = new Random(12345);
        for (var iteration = 0; iteration < 50; iteration++)
        {
            var chars = new char[random.Next(1, 400)];
            for (var i = 0; i < chars.Length; i++)
            {
                // Bias towards surrogates and line-break characters.
                chars[i] = random.Next(6) switch
                {
                    0 => (char)random.Next(0xD800, 0xE000),
                    1 => "\r\n\u2028\u0085"[random.Next(4)],
                    _ => (char)random.Next(0x20, 0x10000),
                };
            }

            var text = new string(chars);
            foreach (var encoding in new[] { TextEncoding.Utf16Le, TextEncoding.Utf16Be })
            {
                var bytes = encodings.Encode(text, encoding);
                var decoded = encodings.DecodeAuto(bytes);
                Assert.Equal(encoding, decoded.Encoding);
                Assert.Equal(text, decoded.Text);
                Assert.Equal(bytes, encodings.Encode(decoded.Text, decoded.Encoding, decoded.OmitBom));
            }
        }
    }

    private static byte[] ManualUtf16(string text, bool bigEndian)
    {
        var bytes = new byte[text.Length * 2];
        for (var i = 0; i < text.Length; i++)
        {
            var hi = (byte)(text[i] >> 8);
            var lo = (byte)text[i];
            bytes[2 * i] = bigEndian ? hi : lo;
            bytes[2 * i + 1] = bigEndian ? lo : hi;
        }

        return bytes;
    }

    private static byte[] Concat(params object[] parts)
    {
        var list = new List<byte>();
        foreach (var part in parts)
        {
            if (part is string s) list.AddRange(Encoding.ASCII.GetBytes(s));
            else list.AddRange((byte[])part);
        }

        return list.ToArray();
    }
}
