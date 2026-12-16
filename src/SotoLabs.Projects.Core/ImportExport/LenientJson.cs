using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>
/// Deserializes import data record by record so one bad value does not reject a whole file. When a
/// value has the wrong type (or an unknown enum name), the offending property is removed and the
/// record is read again, so it falls back to its default.
/// </summary>
internal static class LenientJson
{
    private const int MaxRepairs = 50;

    public static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 64,
    };

    public static List<T> ReadArray<T>(JsonObject root, string property, JsonTypeInfo<T> info, string what, WarningSink sink) where T : class
    {
        var result = new List<T>();
        var node = root[property];
        if (node is null) return result;
        if (node is not JsonArray array)
        {
            sink.Note($"Ignored \"{property}\" because it is not a list");
            return result;
        }
        foreach (var element in array)
        {
            var item = Read(element, info, what, sink);
            if (item is not null) result.Add(item);
        }
        return result;
    }

    public static T? Read<T>(JsonNode? node, JsonTypeInfo<T> info, string what, WarningSink sink) where T : class
    {
        if (node is not JsonObject obj)
        {
            sink.Note($"Skipped {what} records that are not objects");
            return null;
        }
        var repaired = false;
        for (var attempt = 0; attempt <= MaxRepairs; attempt++)
        {
            try
            {
                var value = JsonSerializer.Deserialize(obj, info);
                if (value is null) break;
                if (repaired) sink.Note($"Ignored invalid values in {what} records");
                return value;
            }
            catch (JsonException ex)
            {
                if (!TryRemove(obj, ex.Path)) break;
                repaired = true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or FormatException or OverflowException or ArgumentException)
            {
                break;
            }
        }
        sink.Note($"Skipped unreadable {what} records");
        return null;
    }

    /// <summary>Removes the node at a System.Text.Json error path such as <c>$.checklists[0].items[2].text</c>.</summary>
    internal static bool TryRemove(JsonObject root, string? path)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith('$')) return false;
        var segments = new List<object>(); // string = property, int = index
        var i = 1;
        while (i < path.Length)
        {
            if (path[i] == '.')
            {
                var start = ++i;
                while (i < path.Length && path[i] != '.' && path[i] != '[') i++;
                if (i == start) return false;
                segments.Add(path[start..i]);
            }
            else if (path[i] == '[')
            {
                if (i + 1 < path.Length && path[i + 1] == '\'')
                {
                    var end = path.IndexOf("']", i + 2, StringComparison.Ordinal);
                    if (end < 0) return false;
                    segments.Add(path[(i + 2)..end]);
                    i = end + 2;
                }
                else
                {
                    var end = path.IndexOf(']', i + 1);
                    if (end < 0 || !int.TryParse(path[(i + 1)..end], NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return false;
                    segments.Add(index);
                    i = end + 1;
                }
            }
            else
            {
                return false;
            }
        }
        if (segments.Count == 0) return false;

        JsonNode? current = root;
        for (var s = 0; s < segments.Count - 1; s++)
        {
            current = segments[s] switch
            {
                string name when current is JsonObject o => o[name],
                int index when current is JsonArray a && index < a.Count => a[index],
                _ => null,
            };
            if (current is null) return false;
        }
        switch (segments[^1])
        {
            case string name when current is JsonObject o && o.ContainsKey(name):
                o.Remove(name);
                return true;
            case int index when current is JsonArray a && index < a.Count:
                a.RemoveAt(index);
                return true;
            default:
                return false;
        }
    }
}
