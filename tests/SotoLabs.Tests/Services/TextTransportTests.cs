using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class TextTransportTests
{
    [Theory]
    [InlineData("")]
    [InlineData("plain")]
    [InlineData("é日本😀\r\n\u2028")]
    [InlineData("lone \uD800 high and \uDC00 low")]
    [InlineData("\uDE00\uD83D")]
    [InlineData("\0nul\0")]
    public void Utf16_bytes_round_trip(string text)
    {
        var bytes = TextTransport.ToUtf16Bytes(text);
        Assert.Equal(text.Length * 2, bytes.Length);
        Assert.Equal(text, TextTransport.FromUtf16Bytes(bytes));
    }

    [Fact]
    public void Utf16_bytes_are_little_endian()
    {
        Assert.Equal([0x41, 0x00, 0xAC, 0x20], TextTransport.ToUtf16Bytes("A€"));
    }

    [Fact]
    public void FromUtf16Bytes_handles_null_short_and_odd_input()
    {
        Assert.Equal("", TextTransport.FromUtf16Bytes(null));
        Assert.Equal("", TextTransport.FromUtf16Bytes([]));
        Assert.Equal("", TextTransport.FromUtf16Bytes([0x41]));
        Assert.Equal("A", TextTransport.FromUtf16Bytes([0x41, 0x00, 0x42]));
    }

    [Fact]
    public void Versioned_payload_round_trips()
    {
        var text = "v2 text \uD800 😀";
        byte[] payload = [.. BitConverter.GetBytes(42), .. TextTransport.ToUtf16Bytes(text)];
        Assert.Equal((text, 42), TextTransport.FromVersionedBytes(payload));
    }

    [Fact]
    public void Versioned_payload_prefix_is_little_endian_int()
    {
        Assert.Equal(("A", 0x01020304), TextTransport.FromVersionedBytes([0x04, 0x03, 0x02, 0x01, 0x41, 0x00]));
        Assert.Equal(("", -2), TextTransport.FromVersionedBytes([0xFE, 0xFF, 0xFF, 0xFF]));
    }

    [Fact]
    public void Versioned_payload_handles_null_short_and_odd_input()
    {
        Assert.Equal(("", -1), TextTransport.FromVersionedBytes(null));
        Assert.Equal(("", -1), TextTransport.FromVersionedBytes([1, 0, 0]));
        Assert.Equal(("", 7), TextTransport.FromVersionedBytes([7, 0, 0, 0]));
        Assert.Equal(("", 7), TextTransport.FromVersionedBytes([7, 0, 0, 0, 0x41]));
        Assert.Equal(("A", 7), TextTransport.FromVersionedBytes([7, 0, 0, 0, 0x41, 0, 0x42]));
    }
}
