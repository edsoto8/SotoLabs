using System.Text;
using System.Text.Unicode;
using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>Result of decoding file bytes.</summary>
public sealed record DecodedText(string Text, TextEncoding Encoding, bool OmitBom, bool HasDecodingErrors, bool LooksBinary);

/// <summary>Characters that cannot be written in an encoding.</summary>
public sealed record UnrepresentableInfo(int Count, int FirstIndex);

/// <summary>
/// Byte-exact text encoding without relying on code-page providers (which are not always
/// available in WebAssembly). UTF-16 and Windows-1252 are implemented by hand so that
/// unpaired surrogates and undefined ANSI bytes survive an open/save round trip unchanged.
/// </summary>
public sealed class EncodingService
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding LenientUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    // Windows-1252 bytes 0x80-0x9F. The five bytes the code page leaves undefined map to the
    // matching C1 control characters (as the WHATWG encoding standard does) so they round-trip.
    private static readonly char[] Cp1252High =
    [
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178',
    ];

    private static readonly Dictionary<char, byte> Cp1252Reverse = BuildCp1252Reverse();

    private static Dictionary<char, byte> BuildCp1252Reverse()
    {
        var map = new Dictionary<char, byte>(Cp1252High.Length);
        for (var i = 0; i < Cp1252High.Length; i++) map[Cp1252High[i]] = (byte)(0x80 + i);
        return map;
    }

    /// <summary>Detects the encoding (BOM, UTF-16 heuristics, UTF-8 validation, ANSI fallback) and decodes.</summary>
    public DecodedText DecodeAuto(ReadOnlySpan<byte> bytes, TextEncoding defaultEncoding = TextEncoding.Utf8)
    {
        if (bytes.Length == 0)
        {
            return new DecodedText("", defaultEncoding, false, false, false);
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return DecodeAs(bytes, TextEncoding.Utf8Bom);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return DecodeAs(bytes, TextEncoding.Utf16Le);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return DecodeAs(bytes, TextEncoding.Utf16Be);

        var utf16 = GuessBomlessUtf16(bytes);
        if (utf16 is { } guessed)
        {
            return DecodeAs(bytes, guessed);
        }

        if (Utf8.IsValid(bytes))
        {
            return DecodeAs(bytes, TextEncoding.Utf8);
        }

        return DecodeAs(bytes, TextEncoding.Windows1252);
    }

    /// <summary>Decodes with a specific encoding ("Reopen with encoding").</summary>
    public DecodedText DecodeAs(ReadOnlySpan<byte> bytes, TextEncoding encoding)
    {
        string text;
        var hasErrors = false;
        var omitBom = false;
        var result = encoding;

        switch (encoding)
        {
            case TextEncoding.Utf8:
            case TextEncoding.Utf8Bom:
            {
                var body = bytes;
                if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
                {
                    body = bytes[3..];
                }

                // A BOM in the file always wins so it is written back; choosing "with BOM" adds one.
                result = body.Length != bytes.Length || encoding == TextEncoding.Utf8Bom ? TextEncoding.Utf8Bom : TextEncoding.Utf8;

                if (Utf8.IsValid(body))
                {
                    text = StrictUtf8.GetString(body);
                }
                else
                {
                    hasErrors = true;
                    text = LenientUtf8.GetString(body);
                }

                break;
            }

            case TextEncoding.Utf16Le:
            case TextEncoding.Utf16Be:
            {
                var bigEndian = encoding == TextEncoding.Utf16Be;
                var body = bytes;
                if (bytes.Length >= 2 && (bigEndian ? bytes[0] == 0xFE && bytes[1] == 0xFF : bytes[0] == 0xFF && bytes[1] == 0xFE))
                {
                    body = bytes[2..];
                }
                else
                {
                    omitBom = true;
                }

                text = DecodeUtf16(body, bigEndian, out hasErrors);
                break;
            }

            case TextEncoding.Windows1252:
                text = DecodeCp1252(bytes);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(encoding));
        }

        return new DecodedText(text, result, omitBom, hasErrors, LooksBinary(text));
    }

    /// <summary>Encodes text exactly. Unrepresentable characters become '?' (ANSI) or U+FFFD (UTF-8).</summary>
    public byte[] Encode(string text, TextEncoding encoding, bool omitBom = false)
    {
        switch (encoding)
        {
            case TextEncoding.Utf8:
            case TextEncoding.Utf8Bom:
            {
                var preamble = encoding == TextEncoding.Utf8Bom ? 3 : 0;
                var bytes = new byte[preamble + LenientUtf8.GetByteCount(text)];
                if (preamble > 0)
                {
                    bytes[0] = 0xEF;
                    bytes[1] = 0xBB;
                    bytes[2] = 0xBF;
                }

                LenientUtf8.GetBytes(text, 0, text.Length, bytes, preamble);
                return bytes;
            }

            case TextEncoding.Utf16Le:
            case TextEncoding.Utf16Be:
            {
                var bigEndian = encoding == TextEncoding.Utf16Be;
                var preamble = omitBom ? 0 : 2;
                var bytes = new byte[preamble + text.Length * 2];
                if (preamble > 0)
                {
                    bytes[0] = bigEndian ? (byte)0xFE : (byte)0xFF;
                    bytes[1] = bigEndian ? (byte)0xFF : (byte)0xFE;
                }

                for (int i = 0, o = preamble; i < text.Length; i++, o += 2)
                {
                    var c = text[i];
                    bytes[bigEndian ? o + 1 : o] = (byte)c;
                    bytes[bigEndian ? o : o + 1] = (byte)(c >> 8);
                }

                return bytes;
            }

            case TextEncoding.Windows1252:
            {
                var bytes = new byte[text.Length];
                var length = 0;
                for (var i = 0; i < text.Length; i++)
                {
                    if (TryEncodeCp1252(text[i], out var b))
                    {
                        bytes[length++] = b;
                        continue;
                    }

                    // One '?' per character: a surrogate pair (e.g. an emoji) is a single character.
                    bytes[length++] = (byte)'?';
                    if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
                }

                return length == bytes.Length ? bytes : bytes[..length];
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(encoding));
        }
    }

    /// <summary>Finds characters that would be lost when saving with <paramref name="encoding"/>.</summary>
    public UnrepresentableInfo? FindUnrepresentable(string text, TextEncoding encoding)
    {
        var count = 0;
        var first = -1;

        switch (encoding)
        {
            case TextEncoding.Windows1252:
                for (var i = 0; i < text.Length; i++)
                {
                    if (!TryEncodeCp1252(text[i], out _))
                    {
                        count++;
                        if (first < 0) first = i;
                        // A surrogate pair is one character to the user.
                        if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
                    }
                }

                break;

            case TextEncoding.Utf8:
            case TextEncoding.Utf8Bom:
                // UTF-8 cannot encode unpaired surrogates. (UTF-16 writes them back verbatim.)
                for (var i = 0; i < text.Length; i++)
                {
                    var c = text[i];
                    if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        i++;
                    }
                    else if (char.IsSurrogate(c))
                    {
                        count++;
                        if (first < 0) first = i;
                    }
                }

                break;
        }

        return count == 0 ? null : new UnrepresentableInfo(count, first);
    }

    private static bool TryEncodeCp1252(char c, out byte value)
    {
        if (c < 0x80 || (c >= 0xA0 && c <= 0xFF))
        {
            value = (byte)c;
            return true;
        }

        return Cp1252Reverse.TryGetValue(c, out value);
    }

    private static string DecodeCp1252(ReadOnlySpan<byte> bytes)
    {
        return string.Create(bytes.Length, bytes.ToArray(), static (chars, src) =>
        {
            for (var i = 0; i < src.Length; i++)
            {
                var b = src[i];
                chars[i] = b is >= 0x80 and <= 0x9F ? Cp1252High[b - 0x80] : (char)b;
            }
        });
    }

    private static string DecodeUtf16(ReadOnlySpan<byte> body, bool bigEndian, out bool hasErrors)
    {
        // An odd trailing byte cannot be decoded; it is reported and dropped.
        hasErrors = body.Length % 2 != 0;
        var length = body.Length / 2;
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            var a = body[2 * i];
            var b = body[2 * i + 1];
            chars[i] = bigEndian ? (char)((a << 8) | b) : (char)((b << 8) | a);
        }

        return new string(chars);
    }

    /// <summary>
    /// Recognizes BOM-less UTF-16 by the zero high bytes of mostly-Latin text, the same signal
    /// Windows uses. Requires a strong majority so ordinary binary data is not misread.
    /// </summary>
    private static TextEncoding? GuessBomlessUtf16(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 || bytes.Length % 2 != 0) return null;

        var sample = bytes[..Math.Min(bytes.Length, 4096)];
        int evenZeros = 0, oddZeros = 0;
        for (var i = 0; i + 1 < sample.Length; i += 2)
        {
            if (sample[i] == 0) evenZeros++;
            if (sample[i + 1] == 0) oddZeros++;
        }

        var pairs = sample.Length / 2;
        if (oddZeros > pairs * 0.4 && evenZeros < pairs * 0.05) return TextEncoding.Utf16Le;
        if (evenZeros > pairs * 0.4 && oddZeros < pairs * 0.05) return TextEncoding.Utf16Be;
        return null;
    }

    /// <summary>Heuristic: many NUL or control characters suggest a binary file.</summary>
    private static bool LooksBinary(string text)
    {
        if (text.Length == 0) return false;
        var sample = text.AsSpan(0, Math.Min(text.Length, 8192));
        var control = 0;
        foreach (var c in sample)
        {
            if (c == '\0') return true;
            if (c < 0x20 && c is not '\t' and not '\n' and not '\r' and not '\f' and not '\v' and not '\u001B') control++;
        }

        return control > sample.Length / 10;
    }
}
