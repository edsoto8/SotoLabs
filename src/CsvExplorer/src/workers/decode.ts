/**
 * Decodes file bytes to text: honours UTF-8 / UTF-16 byte order marks, and falls
 * back to Windows-1252 (common for CSVs saved by older Excel versions) when the
 * bytes are not valid UTF-8.
 */
export function decodeBytes(bytes: Uint8Array, partial = false): { text: string; encoding: string } {
  if (bytes[0] === 0xff && bytes[1] === 0xfe) return { text: new TextDecoder('utf-16le').decode(bytes.subarray(2)), encoding: 'UTF-16 LE' };
  if (bytes[0] === 0xfe && bytes[1] === 0xff) return { text: new TextDecoder('utf-16be').decode(bytes.subarray(2)), encoding: 'UTF-16 BE' };
  try {
    // `partial`: the bytes are the start of a file, so a multi-byte character may be
    // cut at the end. Streaming mode holds that tail back instead of failing.
    return { text: new TextDecoder('utf-8', { fatal: true }).decode(bytes, { stream: partial }), encoding: 'UTF-8' };
  } catch {
    return { text: new TextDecoder('windows-1252').decode(bytes), encoding: 'Windows-1252' };
  }
}
