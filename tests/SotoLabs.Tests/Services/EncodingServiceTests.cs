using System.Text;
using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class EncodingServiceTests
{
    private readonly EncodingService encodings = new();

    // ---------------- Detection ----------------

    [Fact]
    public void Detects_utf8_bom()
    {
        var decoded = encodings.DecodeAuto([0xEF, 0xBB, 0xBF, (byte)'h', (byte)'i']);
        Assert.Equal(TextEncoding.Utf8Bom, decoded.Encoding);
        Assert.Equal("hi", decoded.Text);
    }

    [Fact]
    public void Detects_utf16_le_and_be_boms()
    {
        var le = encodings.DecodeAuto([0xFF, 0xFE, (byte)'h', 0, 0xAC, 0x20]);
        Assert.Equal(TextEncoding.Utf16Le, le.Encoding);
        Assert.False(le.OmitBom);
        Assert.Equal("h€", le.Text);

        var be = encodings.DecodeAuto([0xFE, 0xFF, 0, (byte)'h', 0x20, 0xAC]);
        Assert.Equal(TextEncoding.Utf16Be, be.Encoding);
        Assert.False(be.OmitBom);
        Assert.Equal("h€", be.Text);
    }

    [Fact]
    public void Detects_bomless_utf16_le_and_be_for_latin_text()
    {
        var text = "Hello, World!\r\nSecond line.";
        var le = encodings.DecodeAuto(Encoding.Unicode.GetBytes(text));
        Assert.Equal(TextEncoding.Utf16Le, le.Encoding);
        Assert.True(le.OmitBom);
        Assert.Equal(text, le.Text);

        var be = encodings.DecodeAuto(Encoding.BigEndianUnicode.GetBytes(text));
        Assert.Equal(TextEncoding.Utf16Be, be.Encoding);
        Assert.True(be.OmitBom);
        Assert.Equal(text, be.Text);
    }

    [Theory]
    [InlineData(new byte[] { (byte)'A', 0 })]           // too short to guess
    [InlineData(new byte[] { (byte)'A', 0, (byte)'B' })] // odd length
    public void Bomless_utf16_guess_requires_even_length_of_at_least_four(byte[] bytes)
    {
        var decoded = encodings.DecodeAuto(bytes);
        Assert.NotEqual(TextEncoding.Utf16Le, decoded.Encoding);
        Assert.NotEqual(TextEncoding.Utf16Be, decoded.Encoding);
        Assert.Equal(bytes, encodings.Encode(decoded.Text, decoded.Encoding, decoded.OmitBom));
    }

    [Fact]
    public void Plain_ascii_is_utf8()
    {
        var decoded = encodings.DecodeAuto("plain text\n"u8);
        Assert.Equal(TextEncoding.Utf8, decoded.Encoding);
        Assert.False(decoded.OmitBom);
        Assert.False(decoded.HasDecodingErrors);
        Assert.False(decoded.LooksBinary);
    }

    [Fact]
    public void Valid_multibyte_utf8_is_utf8()
    {
        var decoded = encodings.DecodeAuto("naïve café 日本 😀"u8);
        Assert.Equal(TextEncoding.Utf8, decoded.Encoding);
        Assert.Equal("naïve café 日本 😀", decoded.Text);
    }

    [Fact]
    public void Binary_data_is_flagged_as_binary()
    {
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];
        var decoded = encodings.DecodeAuto(png);
        Assert.True(decoded.LooksBinary);
        Assert.Equal(png, encodings.Encode(decoded.Text, decoded.Encoding, decoded.OmitBom));
    }

    [Fact]
    public void Many_control_characters_are_flagged_as_binary()
    {
        var bytes = Enumerable.Repeat((byte)0x01, 20).Concat("abc"u8.ToArray()).ToArray();
        Assert.True(encodings.DecodeAuto(bytes).LooksBinary);
    }

    [Fact]
    public void Tabs_form_feeds_and_escape_are_not_binary()
    {
        Assert.False(encodings.DecodeAuto("\t\f\v\u001B[0m\r\n"u8).LooksBinary);
    }

    [Fact]
    public void Utf16_text_is_not_binary_after_decoding()
    {
        var decoded = encodings.DecodeAuto(Encoding.Unicode.GetBytes("Plain text, many zero bytes"));
        Assert.False(decoded.LooksBinary);
    }

    // ---------------- DecodeAs ----------------

    [Fact]
    public void DecodeAs_utf8_keeps_an_existing_bom()
    {
        var decoded = encodings.DecodeAs([0xEF, 0xBB, 0xBF, (byte)'a'], TextEncoding.Utf8);
        Assert.Equal(TextEncoding.Utf8Bom, decoded.Encoding);
        Assert.Equal("a", decoded.Text);
    }

    [Fact]
    public void DecodeAs_utf8_bom_without_bom_in_file_adds_one_on_save()
    {
        var decoded = encodings.DecodeAs("a"u8, TextEncoding.Utf8Bom);
        Assert.Equal(TextEncoding.Utf8Bom, decoded.Encoding);
        Assert.Equal([0xEF, 0xBB, 0xBF, (byte)'a'], encodings.Encode(decoded.Text, decoded.Encoding));
    }

    [Fact]
    public void DecodeAs_ansi_on_utf8_bytes_produces_mojibake_but_no_errors()
    {
        var decoded = encodings.DecodeAs("é"u8, TextEncoding.Windows1252);
        Assert.Equal("Ã©", decoded.Text);
        Assert.False(decoded.HasDecodingErrors);
    }

    [Theory]
    [InlineData(TextEncoding.Utf16Le, new byte[] { (byte)'a', 0, (byte)'b' }, "a")]
    [InlineData(TextEncoding.Utf16Be, new byte[] { 0, (byte)'a', 0 }, "a")]
    [InlineData(TextEncoding.Utf16Le, new byte[] { 0xFF, 0xFE, (byte)'a' }, "")]
    public void DecodeAs_utf16_with_odd_length_reports_errors_and_drops_trailing_byte(TextEncoding encoding, byte[] bytes, string expected)
    {
        var decoded = encodings.DecodeAs(bytes, encoding);
        Assert.True(decoded.HasDecodingErrors);
        Assert.Equal(expected, decoded.Text);
    }

    [Fact]
    public void DecodeAs_utf16_le_on_big_endian_bom_treats_it_as_content()
    {
        byte[] bytes = [0xFE, 0xFF, 0, (byte)'a'];
        var decoded = encodings.DecodeAs(bytes, TextEncoding.Utf16Le);
        Assert.True(decoded.OmitBom);
        Assert.Equal("\uFFFE\u6100", decoded.Text);
        Assert.Equal(bytes, encodings.Encode(decoded.Text, decoded.Encoding, decoded.OmitBom));
    }

    [Fact]
    public void DecodeAs_and_Encode_reject_unknown_encodings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => encodings.DecodeAs("a"u8, (TextEncoding)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => encodings.Encode("a", (TextEncoding)99));
    }

    // ---------------- Encode ----------------

    [Fact]
    public void Encode_writes_expected_byte_layouts()
    {
        Assert.Equal([(byte)'A', 0xE2, 0x82, 0xAC], encodings.Encode("A€", TextEncoding.Utf8));
        Assert.Equal([0xEF, 0xBB, 0xBF, (byte)'A'], encodings.Encode("A", TextEncoding.Utf8Bom));
        Assert.Equal([0xFF, 0xFE, (byte)'A', 0, 0xAC, 0x20], encodings.Encode("A€", TextEncoding.Utf16Le));
        Assert.Equal([(byte)'A', 0, 0xAC, 0x20], encodings.Encode("A€", TextEncoding.Utf16Le, omitBom: true));
        Assert.Equal([0xFE, 0xFF, 0, (byte)'A', 0x20, 0xAC], encodings.Encode("A€", TextEncoding.Utf16Be));
        Assert.Equal([0, (byte)'A', 0x20, 0xAC], encodings.Encode("A€", TextEncoding.Utf16Be, omitBom: true));
        Assert.Equal([(byte)'A', 0x80], encodings.Encode("A€", TextEncoding.Windows1252));
    }

    [Fact]
    public void Encode_ignores_omitBom_for_utf8()
    {
        Assert.Equal([0xEF, 0xBB, 0xBF, (byte)'A'], encodings.Encode("A", TextEncoding.Utf8Bom, omitBom: true));
        Assert.Equal([(byte)'A'], encodings.Encode("A", TextEncoding.Utf8, omitBom: false));
    }

    [Fact]
    public void Encode_ansi_replaces_unrepresentable_characters_with_question_mark()
    {
        Assert.Equal("a?b"u8.ToArray(), encodings.Encode("a\u0100b", TextEncoding.Windows1252));
        Assert.Equal("??"u8.ToArray(), encodings.Encode("中文", TextEncoding.Windows1252));
    }

    [Fact]
    public void Encode_ansi_replaces_a_surrogate_pair_with_a_single_question_mark()
    {
        // The save dialog says "1 character ... would be replaced with '?'", so one '?' is expected
        // (this is also what Encoding.GetEncoding(1252) with a replacement fallback does).
        Assert.Equal(1, encodings.FindUnrepresentable("😀", TextEncoding.Windows1252)!.Count);
        Assert.Equal("a?b"u8.ToArray(), encodings.Encode("a😀b", TextEncoding.Windows1252));
    }

    [Fact]
    public void Encode_utf8_replaces_lone_surrogates_with_replacement_character()
    {
        Assert.Equal([(byte)'a', 0xEF, 0xBF, 0xBD, (byte)'b'], encodings.Encode("a\uD800b", TextEncoding.Utf8));
    }

    // ---------------- FindUnrepresentable ----------------

    [Theory]
    [InlineData("plain ASCII")]
    [InlineData("€ ‚ ƒ „ … † ‡ ˆ ‰ Š ‹ Œ Ž ‘ ’ “ ” • – — ˜ ™ š › œ ž Ÿ")]
    [InlineData("Latin-1: é ñ ü ß ÿ \u00A0")]
    [InlineData("\u0081\u008D\u008F\u0090\u009D")]
    [InlineData("")]
    public void Ansi_representable_text_has_no_problems(string text)
    {
        Assert.Null(encodings.FindUnrepresentable(text, TextEncoding.Windows1252));
    }

    [Fact]
    public void Ansi_emoji_surrogate_pair_counts_once()
    {
        var info = encodings.FindUnrepresentable("smile 😀", TextEncoding.Windows1252);
        Assert.NotNull(info);
        Assert.Equal(1, info.Count);
        Assert.Equal(6, info.FirstIndex);
    }

    [Fact]
    public void Ansi_counts_each_character_and_reports_the_first_index()
    {
        var info = encodings.FindUnrepresentable("a😀b😀c中", TextEncoding.Windows1252);
        Assert.Equal(new UnrepresentableInfo(3, 1), info);
    }

    [Fact]
    public void Ansi_cjk_counts_each_character()
    {
        Assert.Equal(new UnrepresentableInfo(4, 3), encodings.FindUnrepresentable("abc日本語文", TextEncoding.Windows1252));
    }

    [Fact]
    public void Ansi_lone_surrogates_count_individually()
    {
        Assert.Equal(new UnrepresentableInfo(2, 0), encodings.FindUnrepresentable("\uD800\uD800", TextEncoding.Windows1252));
        Assert.Equal(new UnrepresentableInfo(2, 0), encodings.FindUnrepresentable("\uDC00\uD800", TextEncoding.Windows1252));
    }

    [Theory]
    [InlineData(TextEncoding.Utf8)]
    [InlineData(TextEncoding.Utf8Bom)]
    public void Utf8_lone_surrogates_are_unrepresentable(TextEncoding encoding)
    {
        Assert.Equal(new UnrepresentableInfo(1, 1), encodings.FindUnrepresentable("a\uD800b", encoding));
        Assert.Equal(new UnrepresentableInfo(1, 0), encodings.FindUnrepresentable("\uDC00", encoding));
        Assert.Equal(new UnrepresentableInfo(2, 2), encodings.FindUnrepresentable("😀\uDE00\uD83D", encoding));
        Assert.Equal(new UnrepresentableInfo(1, 4), encodings.FindUnrepresentable("x😀y\uD83D", encoding));
    }

    [Theory]
    [InlineData(TextEncoding.Utf8)]
    [InlineData(TextEncoding.Utf8Bom)]
    [InlineData(TextEncoding.Utf16Le)]
    [InlineData(TextEncoding.Utf16Be)]
    public void Unicode_encodings_represent_all_well_formed_text(TextEncoding encoding)
    {
        Assert.Null(encodings.FindUnrepresentable("日本語 😀 👨‍👩‍👧 e\u0301 שלום €", encoding));
    }

    [Theory]
    [InlineData(TextEncoding.Utf16Le)]
    [InlineData(TextEncoding.Utf16Be)]
    public void Utf16_represents_lone_surrogates(TextEncoding encoding)
    {
        Assert.Null(encodings.FindUnrepresentable("\uD800 \uDC00", encoding));
    }
}
