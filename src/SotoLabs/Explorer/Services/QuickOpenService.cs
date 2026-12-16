using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

public enum QuickOpenSource
{
    Index,
    Listing,
    Recent,
    Frequent,
    Bookmark,
}

/// <summary>
/// A candidate supplied by the caller (recent items, frequent folders, bookmarks, the current
/// folder's listing). <see cref="Boost"/> is added to the match score.
/// </summary>
public sealed record QuickOpenCandidate(string RootId, string Path, bool IsDirectory, QuickOpenSource Source, int Boost = 0,
    long? ModifiedMs = null, string? DisplayName = null)
{
    public string Name => DisplayName ?? EntryPath.Name(Path);
}

public sealed class QuickOpenResult
{
    public required string RootId { get; init; }
    public required string Path { get; init; }
    public bool IsDirectory { get; init; }
    public required string Name { get; init; }
    public string DirectoryPath => EntryPath.Parent(Path);
    public FileKind Kind { get; init; }
    public long? ModifiedMs { get; init; }
    public int Score { get; set; }
    public List<MatchRange> NameRanges { get; init; } = [];
    public QuickOpenSource Source { get; set; }

    public EntryRef Ref => new(RootId, Path, IsDirectory);
}

/// <summary>
/// Ranks files and folders for Quick Open (Ctrl/Cmd+P) across every loaded index plus
/// caller-supplied candidates. Matching reuses the search language (<see cref="SearchQuery"/>):
/// every token must match the name, or a folder name in the path ("proj sotolab" finds files under
/// Projects/SotoLabs). Exact names beat prefixes, prefixes beat fuzzy matches; recent, frequent and
/// bookmarked items get a boost. When a query only extends the previous one, just the previous
/// matches are re-scored (incremental narrowing).
/// </summary>
public sealed class QuickOpenService(FileIndexService index)
{
    /// <summary>Bonus when the name without its extension equals the query.</summary>
    public const int StemBonus = 150;

    private string? lastText;
    private int lastIndexVersion = -1;
    private string lastRootsKey = "";
    private List<(IndexedLocation Index, int Item)>? lastMatches;

    /// <summary>Index entries scored by the last query (diagnostics and benchmarks).</summary>
    public int LastScanned { get; private set; }

    public bool LastWasIncremental { get; private set; }

    /// <param name="rootIds">Locations whose indexes to search; null = every loaded index.</param>
    public IReadOnlyList<QuickOpenResult> Query(string text, IEnumerable<QuickOpenCandidate> extra, int limit = 50,
        IReadOnlyCollection<string>? rootIds = null)
    {
        text ??= "";
        var candidates = extra.ToList();
        var query = SearchQuery.Parse(text);
        var best = new Dictionary<(string, string), QuickOpenResult>();

        if (query.IsEmpty)
        {
            // Nothing typed: recent, frequent and bookmarked items, best boost first.
            foreach (var c in candidates.Where(c => c.Source != QuickOpenSource.Index && c.Source != QuickOpenSource.Listing))
            {
                Offer(best, c.RootId, c.Path, c.IsDirectory, c.Name, c.ModifiedMs, c.Boost + SourceRank(c.Source), [], c.Source);
            }

            return Top(best, limit);
        }

        foreach (var c in candidates)
        {
            var entry = new FileEntry(c.RootId, EntryPath.Parent(c.Path), c.Name, c.IsDirectory) { ModifiedMs = c.ModifiedMs };
            var ranges = new List<MatchRange>();
            var score = Score(query, entry, entry.Name.ToLowerInvariant(), c.Path.ToLowerInvariant(), ranges);
            if (score == 0) continue;
            Offer(best, c.RootId, c.Path, c.IsDirectory, c.Name, c.ModifiedMs, score + c.Boost, ranges, c.Source);
        }

        ScanIndexes(text, query, best, limit, rootIds);
        return Top(best, limit);
    }

    private void ScanIndexes(string text, SearchQuery query, Dictionary<(string, string), QuickOpenResult> best, int limit,
        IReadOnlyCollection<string>? rootIds)
    {
        var indexes = (rootIds ?? index.IndexedRoots).Select(index.GetEntries).OfType<IndexedLocation>().ToList();
        var rootsKey = string.Join('|', indexes.Select(i => i.RootId + "@" + i.BuiltAt));

        // Narrowing is only safe when the new query is the old one with more characters typed and
        // has no negations, quotes or operators (those can widen a match as they grow), and every
        // previous token was long enough to have been tried against the path too.
        var incremental = lastMatches is not null && lastText is not null && text.StartsWith(lastText, StringComparison.Ordinal)
                          && lastIndexVersion == index.Version && lastRootsKey == rootsKey
                          && IsNarrowable(text) && FuzzyMatcher.Tokenize(lastText).All(t => t.Length >= 3);
        LastWasIncremental = incremental;

        var matches = new List<(IndexedLocation, int)>();
        // Keep the top results in a min-heap; everything that matched is remembered for narrowing.
        var heap = new PriorityQueue<(IndexedLocation Index, int Item), int>();
        var keep = Math.Max(limit * 2, 100);
        var scanned = 0;

        void Consider(IndexedLocation idx, int i)
        {
            scanned++;
            var e = idx.Entries[i];
            var score = Score(query, e, idx.NameLower(i), null, null);
            if (score == 0) return;
            matches.Add((idx, i));
            if (heap.Count < keep) heap.Enqueue((idx, i), score);
            else if (heap.TryPeek(out _, out var min) && score > min) heap.EnqueueDequeue((idx, i), score);
        }

        if (incremental)
        {
            foreach (var (idx, i) in lastMatches!) Consider(idx, i);
        }
        else
        {
            foreach (var idx in indexes)
            {
                for (var i = 0; i < idx.Count; i++) Consider(idx, i);
            }
        }

        LastScanned = scanned;
        lastText = text;
        lastIndexVersion = index.Version;
        lastRootsKey = rootsKey;
        lastMatches = matches;

        while (heap.TryDequeue(out var item, out _))
        {
            var e = item.Index.Entries[item.Item];
            var ranges = new List<MatchRange>();
            var score = Score(query, e, item.Index.NameLower(item.Item), item.Index.PathLower(item.Item), ranges);
            Offer(best, e.RootId, e.Path, e.IsDirectory, e.Name, e.ModifiedMs, score, ranges, QuickOpenSource.Index);
        }
    }

    private static bool IsNarrowable(string text) => text.IndexOfAny(['-', '"', ':']) < 0;

    /// <summary>Match score plus small structural bonuses: shallow paths and exact names rank higher.</summary>
    private static int Score(SearchQuery query, FileEntry e, string nameLower, string? pathLower, List<MatchRange>? ranges)
    {
        var score = query.Evaluate(e, nameLower, pathLower, ranges);
        if (score == 0) return 0;
        // "readme" → README.md: the name without its extension equals the query.
        if (query.Terms.Count == 1 && query.Phrases.Count == 0 && !e.IsDirectory && e.Extension.Length > 0
            && nameLower.Length == query.Terms[0].Length + e.Extension.Length + 1 && nameLower.StartsWith(query.Terms[0], StringComparison.Ordinal))
        {
            score += StemBonus;
        }

        var depth = 0;
        foreach (var c in e.ParentPath) if (c == '/') depth++;
        if (e.ParentPath.Length > 0) depth++;
        return score + Math.Max(0, 20 - depth * 3);
    }

    private static int SourceRank(QuickOpenSource source) => source switch
    {
        QuickOpenSource.Bookmark => 300,
        QuickOpenSource.Recent => 200,
        QuickOpenSource.Frequent => 150,
        QuickOpenSource.Listing => 50,
        _ => 0,
    };

    private static void Offer(Dictionary<(string, string), QuickOpenResult> best, string rootId, string path, bool isDirectory, string name,
        long? modified, int score, List<MatchRange> ranges, QuickOpenSource source)
    {
        var key = (rootId, path);
        if (best.TryGetValue(key, out var existing))
        {
            // The same item from several sources: keep the best score and the most meaningful label.
            if (score > existing.Score) existing.Score = score;
            if (source != QuickOpenSource.Index && (existing.Source == QuickOpenSource.Index || SourceRank(source) > SourceRank(existing.Source)))
            {
                existing.Source = source;
            }

            if (existing.NameRanges.Count == 0 && ranges.Count > 0) existing.NameRanges.AddRange(ranges);
            return;
        }

        best[key] = new QuickOpenResult
        {
            RootId = rootId,
            Path = path,
            IsDirectory = isDirectory,
            Name = name,
            Kind = isDirectory ? FileKind.Folder : FileKinds.FromExtension(EntryPath.Extension(name), name),
            ModifiedMs = modified,
            Score = score,
            NameRanges = ranges,
            Source = source,
        };
    }

    private static List<QuickOpenResult> Top(Dictionary<(string, string), QuickOpenResult> best, int limit) =>
        best.Values
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Name, NaturalComparer.Instance)
            .ThenBy(r => r.Path, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

    /// <summary>Forgets the narrowing cache (e.g. when the palette closes).</summary>
    public void Reset()
    {
        lastText = null;
        lastMatches = null;
    }
}
