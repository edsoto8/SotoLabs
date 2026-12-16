using System.Runtime.InteropServices;

namespace SotoLabs.Notepad.Services;

/// <summary>
/// Moves text between .NET and JavaScript as raw UTF-16 code units in a byte array. Byte
/// arrays use Blazor's binary interop (no JSON escaping) and, unlike UTF-8 or TextDecoder,
/// preserve unpaired surrogates exactly.
/// </summary>
public static class TextTransport
{
    public static byte[] ToUtf16Bytes(string text) => MemoryMarshal.AsBytes(text.AsSpan()).ToArray();

    public static string FromUtf16Bytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < 2) return "";
        var chars = MemoryMarshal.Cast<byte, char>(bytes.AsSpan(0, bytes.Length & ~1));
        return new string(chars);
    }

    /// <summary>Reads the editor's "version + UTF-16" payload (4-byte little-endian version prefix).</summary>
    public static (string Text, int Version) FromVersionedBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < 4) return ("", -1);
        var version = BitConverter.ToInt32(bytes, 0);
        var body = bytes.AsSpan(4, (bytes.Length - 4) & ~1);
        return (new string(MemoryMarshal.Cast<byte, char>(body)), version);
    }
}
