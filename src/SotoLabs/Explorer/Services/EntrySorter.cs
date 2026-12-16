using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>
/// "Natural" file-name order: case-insensitive, with digit runs compared by value, so
/// "file2" sorts before "file10". Ties fall back to ordinal order for a stable total order.
/// </summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            var a = x[i];
            var b = y[j];
            if (char.IsAsciiDigit(a) && char.IsAsciiDigit(b))
            {
                var si = i;
                var sj = j;
                while (si < x.Length && x[si] == '0') si++;
                while (sj < y.Length && y[sj] == '0') sj++;
                var ei = si;
                var ej = sj;
                while (ei < x.Length && char.IsAsciiDigit(x[ei])) ei++;
                while (ej < y.Length && char.IsAsciiDigit(y[ej])) ej++;
                var lenA = ei - si;
                var lenB = ej - sj;
                if (lenA != lenB) return lenA.CompareTo(lenB);
                var cmp = string.CompareOrdinal(x, si, y, sj, lenA);
                if (cmp != 0) return cmp;
                // Same value: fewer leading zeros first ("1" before "01").
                var zeros = (si - i).CompareTo(sj - j);
                if (zeros != 0) return zeros;
                i = ei;
                j = ej;
                continue;
            }

            var ca = char.ToLowerInvariant(a);
            var cb = char.ToLowerInvariant(b);
            if (ca != cb) return ca.CompareTo(cb);
            i++;
            j++;
        }

        var length = (x.Length - i).CompareTo(y.Length - j);
        return length != 0 ? length : string.CompareOrdinal(x, y);
    }
}

public static class EntrySorter
{
    /// <summary>Sorts in place. Folders first (unless disabled) for every column; names break ties.</summary>
    public static void Sort(List<FileEntry> entries, SortSpec spec, Func<FileEntry, string>? locationOf = null)
    {
        if (spec.Column == SortColumn.Relevance)
        {
            // Results arrive best-first; keep that order (stable), only applying folders-first if asked.
            if (spec.FoldersFirst)
            {
                var folders = entries.Where(e => e.IsDirectory).ToList();
                var files = entries.Where(e => !e.IsDirectory).ToList();
                entries.Clear();
                entries.AddRange(folders);
                entries.AddRange(files);
            }

            return;
        }

        var comparison = Comparison(spec, locationOf);
        // List.Sort is unstable; the comparison ends in a total order (name, then path) so results are deterministic.
        entries.Sort(comparison);
    }

    public static Comparison<FileEntry> Comparison(SortSpec spec, Func<FileEntry, string>? locationOf = null)
    {
        var names = NaturalComparer.Instance;
        var sign = spec.Descending ? -1 : 1;
        return (a, b) =>
        {
            if (spec.FoldersFirst && a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
            var result = spec.Column switch
            {
                SortColumn.Extension => string.CompareOrdinal(a.Extension, b.Extension),
                SortColumn.Type => string.Compare(FileKinds.Describe(a), FileKinds.Describe(b), StringComparison.OrdinalIgnoreCase),
                // Unknown sizes/dates sort as smallest/oldest so they never hide among real values.
                SortColumn.Size => Nullable.Compare(a.Size, b.Size),
                SortColumn.Modified => Nullable.Compare(a.ModifiedMs, b.ModifiedMs),
                SortColumn.Location => names.Compare(locationOf?.Invoke(a) ?? a.ParentPath, locationOf?.Invoke(b) ?? b.ParentPath),
                _ => 0,
            };
            if (result == 0) result = names.Compare(a.Name, b.Name);
            if (result == 0) result = string.CompareOrdinal(a.ParentPath, b.ParentPath);
            if (result == 0) result = string.CompareOrdinal(a.RootId, b.RootId);
            return result * sign;
        };
    }
}
