using System.Globalization;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Explorer.Models;

/// <summary>
/// A parsed search: free-text terms plus operator filters.
/// <code>
///   ext:cs path:services settlement     ext:pdf,docx      size:>10MB     size:1MB..50MB
///   modified:today | yesterday | last7days | thisweek | thismonth | thisyear | >2024-01-01 | 2024-03
///   type:folder | file | image | code | pdf | ...      name:invoice*      "exact phrase"      -ext:log
/// </code>
/// Operators combine with AND; a leading '-' negates an operator or term. Unknown operators are
/// treated as ordinary text (file names can contain ':'). Malformed values are reported in
/// <see cref="Errors"/> and ignored rather than silently matching nothing.
/// </summary>
public sealed class SearchQuery
{
    public string Text { get; private init; } = "";

    /// <summary>Lower-case free-text tokens; all must match the name or relative path.</summary>
    public List<string> Terms { get; } = [];

    /// <summary>Lower-case quoted phrases (substring, never fuzzy).</summary>
    public List<string> Phrases { get; } = [];

    public List<string> ExcludedTerms { get; } = [];
    public HashSet<string> Extensions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ExcludedExtensions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> NamePatterns { get; } = [];
    public List<string> PathFragments { get; } = [];
    public List<string> ExcludedPaths { get; } = [];
    public HashSet<FileKind> Kinds { get; } = [];
    public HashSet<FileKind> ExcludedKinds { get; } = [];

    /// <summary>type:file — anything but folders.</summary>
    public bool FilesOnly { get; private set; }

    public long? MinSize { get; private set; }
    public long? MaxSize { get; private set; }

    /// <summary>Inclusive lower bound, Unix ms.</summary>
    public long? ModifiedFrom { get; private set; }

    /// <summary>Exclusive upper bound, Unix ms.</summary>
    public long? ModifiedTo { get; private set; }

    public List<string> Errors { get; } = [];

    public bool Fuzzy { get; private init; } = true;

    public bool HasFilters =>
        Extensions.Count > 0 || ExcludedExtensions.Count > 0 || NamePatterns.Count > 0 || PathFragments.Count > 0 || ExcludedPaths.Count > 0
        || Kinds.Count > 0 || ExcludedKinds.Count > 0 || FilesOnly || MinSize is not null || MaxSize is not null
        || ModifiedFrom is not null || ModifiedTo is not null;

    public bool HasTerms => Terms.Count > 0 || Phrases.Count > 0 || ExcludedTerms.Count > 0;

    public bool IsEmpty => !HasFilters && !HasTerms;

    /// <summary>Filters that need file metadata (size / date) which may still be loading.</summary>
    public bool NeedsMetadata => MinSize is not null || MaxSize is not null || ModifiedFrom is not null || ModifiedTo is not null;

    public static readonly IReadOnlyList<string> Operators = ["ext", "name", "path", "size", "modified", "type"];

    public static SearchQuery Parse(string? text, DateTimeOffset? now = null, bool fuzzy = true)
    {
        var query = new SearchQuery { Text = text ?? "", Fuzzy = fuzzy };
        var clock = now ?? DateTimeOffset.Now;
        foreach (var raw in Split(text ?? ""))
        {
            var negate = raw.Length > 1 && raw[0] == '-';
            var token = negate ? raw[1..] : raw;
            if (token.Length >= 2 && token[0] == '"')
            {
                var phrase = token.Trim('"').ToLowerInvariant();
                if (phrase.Length == 0) continue;
                (negate ? query.ExcludedTerms : query.Phrases).Add(phrase);
                continue;
            }

            var colon = token.IndexOf(':');
            if (colon > 0)
            {
                var op = token[..colon].ToLowerInvariant();
                var value = token[(colon + 1)..].Trim('"');
                if (Operators.Contains(op))
                {
                    if (value.Length == 0)
                    {
                        query.Errors.Add($"{op}: needs a value");
                        continue;
                    }

                    query.ApplyOperator(op, value, negate, clock);
                    continue;
                }
            }

            var term = token.ToLowerInvariant();
            (negate ? query.ExcludedTerms : query.Terms).Add(term);
        }

        return query;
    }

    /// <summary>Splits on whitespace, keeping "quoted phrases" (also after op:) together.</summary>
    private static List<string> Split(string text)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (current.Length > 0) parts.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0) parts.Add(current.ToString());
        return parts;
    }

    private void ApplyOperator(string op, string value, bool negate, DateTimeOffset now)
    {
        switch (op)
        {
            case "ext":
                foreach (var e in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    (negate ? ExcludedExtensions : Extensions).Add(e.TrimStart('*').TrimStart('.').ToLowerInvariant());
                }

                break;
            case "name":
                if (negate) ExcludedTerms.Add(value.ToLowerInvariant());
                else NamePatterns.Add(value.ToLowerInvariant());
                break;
            case "path":
                (negate ? ExcludedPaths : PathFragments).Add(value.Replace('\\', '/').Trim('/').ToLowerInvariant());
                break;
            case "type":
                foreach (var t in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (t.Equals("file", StringComparison.OrdinalIgnoreCase))
                    {
                        if (negate) ExcludedKinds.UnionWith(Enum.GetValues<FileKind>().Where(k => k != FileKind.Folder));
                        else FilesOnly = true;
                    }
                    else if (FileKinds.TryParseKind(t, out var kind))
                    {
                        (negate ? ExcludedKinds : Kinds).Add(kind);
                    }
                    else
                    {
                        Errors.Add($"type:{t} is not a known type");
                    }
                }

                break;
            case "size":
                if (negate || !ApplySize(value)) Errors.Add($"size:{value} is not a valid size filter (try size:>10MB)");
                break;
            case "modified":
                if (negate || !ApplyModified(value, now)) Errors.Add($"modified:{value} is not a valid date filter (try modified:last7days)");
                break;
        }
    }

    private bool ApplySize(string value)
    {
        if (value.Equals("empty", StringComparison.OrdinalIgnoreCase))
        {
            MinSize = 0;
            MaxSize = 0;
            return true;
        }

        var range = value.Split("..");
        if (range.Length == 2)
        {
            if (!TryParseSize(range[0], out var lo) || !TryParseSize(range[1], out var hi)) return false;
            MinSize = lo;
            MaxSize = hi;
            return true;
        }

        if (value.StartsWith(">="))
        {
            if (!TryParseSize(value[2..], out var s)) return false;
            MinSize = s;
        }
        else if (value.StartsWith("<="))
        {
            if (!TryParseSize(value[2..], out var s)) return false;
            MaxSize = s;
        }
        else if (value.StartsWith('>'))
        {
            if (!TryParseSize(value[1..], out var s)) return false;
            MinSize = s + 1;
        }
        else if (value.StartsWith('<'))
        {
            if (!TryParseSize(value[1..], out var s)) return false;
            MaxSize = Math.Max(0, s - 1);
        }
        else
        {
            if (!TryParseSize(value.TrimStart('='), out var s)) return false;
            MinSize = s;
            MaxSize = s;
        }

        return true;
    }

    /// <summary>Parses "10MB", "1.5 GB", "100k", "512" (bytes). Units are binary (1 KB = 1024 bytes).</summary>
    public static bool TryParseSize(string text, out long bytes)
    {
        bytes = 0;
        text = text.Trim();
        var i = 0;
        while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.')) i++;
        if (i == 0 || !double.TryParse(text[..i], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return false;
        var unit = text[i..].Trim().ToLowerInvariant();
        double multiplier = unit switch
        {
            "" or "b" => 1,
            "k" or "kb" or "kib" => 1024,
            "m" or "mb" or "mib" => 1024 * 1024,
            "g" or "gb" or "gib" => 1024d * 1024 * 1024,
            "t" or "tb" or "tib" => 1024d * 1024 * 1024 * 1024,
            _ => -1,
        };
        if (multiplier < 0) return false;
        bytes = (long)Math.Round(number * multiplier);
        return true;
    }

    private bool ApplyModified(string value, DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        long Ms(DateTimeOffset d) => d.ToUnixTimeMilliseconds();
        var v = value.ToLowerInvariant();
        switch (v)
        {
            case "today":
                ModifiedFrom = Ms(today);
                return true;
            case "yesterday":
                ModifiedFrom = Ms(today.AddDays(-1));
                ModifiedTo = Ms(today);
                return true;
            case "thisweek":
            {
                var start = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)); // Monday
                ModifiedFrom = Ms(start);
                return true;
            }
            case "lastweek":
            {
                var start = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
                ModifiedFrom = Ms(start.AddDays(-7));
                ModifiedTo = Ms(start);
                return true;
            }
            case "thismonth":
                ModifiedFrom = Ms(new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset));
                return true;
            case "thisyear":
                ModifiedFrom = Ms(new DateTimeOffset(now.Year, 1, 1, 0, 0, 0, now.Offset));
                return true;
        }

        if (v.StartsWith("last") && v.EndsWith("days") && int.TryParse(v[4..^4], out var days) && days > 0)
        {
            ModifiedFrom = Ms(today.AddDays(-(days - 1)));
            return true;
        }

        if (v.StartsWith("last") && v.EndsWith("hours") && int.TryParse(v[4..^5], out var hours) && hours > 0)
        {
            ModifiedFrom = Ms(now.AddHours(-hours));
            return true;
        }

        if (v.Contains(".."))
        {
            var parts = v.Split("..");
            if (parts.Length != 2 || !TryParseDate(parts[0], now, out var a, out _) || !TryParseDate(parts[1], now, out _, out var b)) return false;
            ModifiedFrom = Ms(a);
            ModifiedTo = Ms(b);
            return true;
        }

        if (v.StartsWith(">=") || v.StartsWith('>'))
        {
            var strict = !v.StartsWith(">=");
            if (!TryParseDate(v.TrimStart('>', '='), now, out var from, out var to)) return false;
            ModifiedFrom = Ms(strict ? to : from);
            return true;
        }

        if (v.StartsWith("<=") || v.StartsWith('<'))
        {
            var strict = !v.StartsWith("<=");
            if (!TryParseDate(v.TrimStart('<', '='), now, out var from, out var to)) return false;
            ModifiedTo = Ms(strict ? from : to);
            return true;
        }

        if (TryParseDate(v, now, out var start2, out var end2))
        {
            ModifiedFrom = Ms(start2);
            ModifiedTo = Ms(end2);
            return true;
        }

        return false;
    }

    /// <summary>Parses yyyy, yyyy-MM or yyyy-MM-dd as a [start, end) range in the local offset.</summary>
    private static bool TryParseDate(string text, DateTimeOffset now, out DateTimeOffset start, out DateTimeOffset end)
    {
        start = end = default;
        var parts = text.Split('-');
        try
        {
            if (parts.Length == 1 && parts[0].Length == 4 && int.TryParse(parts[0], out var y))
            {
                start = new DateTimeOffset(y, 1, 1, 0, 0, 0, now.Offset);
                end = start.AddYears(1);
                return true;
            }

            if (parts.Length == 2 && int.TryParse(parts[0], out y) && int.TryParse(parts[1], out var m))
            {
                start = new DateTimeOffset(y, m, 1, 0, 0, 0, now.Offset);
                end = start.AddMonths(1);
                return true;
            }

            if (parts.Length == 3 && int.TryParse(parts[0], out y) && int.TryParse(parts[1], out m) && int.TryParse(parts[2], out var d))
            {
                start = new DateTimeOffset(y, m, d, 0, 0, 0, now.Offset);
                end = start.AddDays(1);
                return true;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
        }

        return false;
    }

    // ---- evaluation -------------------------------------------------------------------------

    /// <summary>True when the entry passes every operator filter (terms are not considered).</summary>
    public bool PassesFilters(FileEntry e)
    {
        if (FilesOnly && e.IsDirectory) return false;
        if (Kinds.Count > 0 && !Kinds.Contains(e.Kind)) return false;
        if (ExcludedKinds.Contains(e.Kind)) return false;
        if (Extensions.Count > 0 && (e.IsDirectory || !Extensions.Contains(e.Extension))) return false;
        if (ExcludedExtensions.Count > 0 && !e.IsDirectory && ExcludedExtensions.Contains(e.Extension)) return false;
        if (MinSize is not null || MaxSize is not null)
        {
            if (e.IsDirectory || e.Size is not { } size) return false;
            if (MinSize is { } min && size < min) return false;
            if (MaxSize is { } max && size > max) return false;
        }

        if (ModifiedFrom is not null || ModifiedTo is not null)
        {
            if (e.ModifiedMs is not { } ms) return false;
            if (ModifiedFrom is { } from && ms < from) return false;
            if (ModifiedTo is { } to && ms >= to) return false;
        }

        if (NamePatterns.Count > 0)
        {
            var lower = e.Name.ToLowerInvariant();
            foreach (var pattern in NamePatterns)
            {
                if (!Wildcard.IsMatch(pattern, lower)) return false;
            }
        }

        if (PathFragments.Count > 0 || ExcludedPaths.Count > 0)
        {
            var path = e.Path.ToLowerInvariant();
            foreach (var fragment in PathFragments)
            {
                if (!path.Contains(fragment, StringComparison.Ordinal)) return false;
            }

            foreach (var fragment in ExcludedPaths)
            {
                if (path.Contains(fragment, StringComparison.Ordinal)) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Scores an entry: 0 = no match. Terms match the name (full weight) or, failing that, the
    /// relative path (reduced weight). <paramref name="nameRanges"/> receives highlight ranges
    /// within the name.
    /// </summary>
    public int Evaluate(FileEntry e, List<MatchRange>? nameRanges = null) =>
        Evaluate(e, e.Name.ToLowerInvariant(), null, nameRanges);

    /// <param name="nameLower">Pre-lowered name (index entries keep it).</param>
    /// <param name="pathLower">Pre-lowered relative path, or null to compute on demand.</param>
    public int Evaluate(FileEntry e, string nameLower, string? pathLower, List<MatchRange>? nameRanges = null)
    {
        if (!PassesFilters(e)) return 0;
        if (!HasTerms) return 1;

        var score = 0;
        foreach (var term in ExcludedTerms)
        {
            pathLower ??= e.Path.ToLowerInvariant();
            if (pathLower.Contains(term, StringComparison.Ordinal)) return 0;
        }

        foreach (var phrase in Phrases)
        {
            var i = nameLower.IndexOf(phrase, StringComparison.Ordinal);
            if (i >= 0)
            {
                nameRanges?.Add(new MatchRange(i, phrase.Length));
                score += FuzzyMatcher.WordSubstring;
                continue;
            }

            pathLower ??= e.Path.ToLowerInvariant();
            if (!pathLower.Contains(phrase, StringComparison.Ordinal)) return 0;
            score += FuzzyMatcher.FuzzyBase;
        }

        foreach (var term in Terms)
        {
            var s = FuzzyMatcher.Score(term, e.Name, nameLower, Fuzzy, nameRanges);
            if (s > 0)
            {
                score += s;
                continue;
            }

            // Folder names in the path: "proj sotolab" finds files inside Projects/SotoLabs.
            pathLower ??= e.Path.ToLowerInvariant();
            var parentLength = Math.Max(0, pathLower.Length - nameLower.Length);
            var p = pathLower.IndexOf(term, StringComparison.Ordinal);
            if (p >= 0 && p < parentLength)
            {
                score += FuzzyMatcher.FuzzyBase + 50;
                continue;
            }

            if (Fuzzy && term.Length >= 3)
            {
                var ps = FuzzyMatcher.Score(term, e.Path, pathLower, true);
                if (ps > 0)
                {
                    score += Math.Min(ps, FuzzyMatcher.FuzzyBase) / 2;
                    continue;
                }
            }

            return 0;
        }

        if (nameRanges is { Count: > 1 }) FuzzyMatcher.Normalize(nameRanges);
        return Math.Max(1, score);
    }
}

/// <summary>Case-insensitive '*' and '?' wildcards; without wildcards, a substring test.</summary>
public static class Wildcard
{
    public static bool IsMatch(string pattern, string text)
    {
        if (pattern.IndexOfAny(['*', '?']) < 0) return text.Contains(pattern, StringComparison.Ordinal);
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == text[t]))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}
