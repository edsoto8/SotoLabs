namespace SotoLabs.Explorer.Services;

/// <summary>A highlighted span in a matched string.</summary>
public readonly record struct MatchRange(int Start, int Length);

/// <summary>
/// Scores how well a query token matches a string. Tiers, best first: exact, prefix, substring at
/// a word start, substring anywhere, then (when fuzzy) an in-order subsequence that rewards word
/// starts and consecutive characters — so "tog pre" finds "Toggle Preview" and "prgcs" finds
/// "Program.cs". Returns 0 for no match. Allocation-free unless ranges are requested.
/// </summary>
public static class FuzzyMatcher
{
    public const int Exact = 1000;
    public const int Prefix = 800;
    public const int WordSubstring = 600;
    public const int Substring = 400;
    public const int FuzzyBase = 100;

    /// <param name="token">Lower-case query token.</param>
    /// <param name="target">Original string (used for camelCase boundaries).</param>
    /// <param name="targetLower">Lower-case target.</param>
    public static int Score(string token, string target, string targetLower, bool fuzzy, List<MatchRange>? ranges = null)
    {
        if (token.Length == 0) return 1;
        if (token.Length > targetLower.Length) return 0;

        if (token.Length == targetLower.Length && string.Equals(token, targetLower, StringComparison.Ordinal))
        {
            ranges?.Add(new MatchRange(0, target.Length));
            return Exact;
        }

        var index = targetLower.IndexOf(token, StringComparison.Ordinal);
        if (index == 0)
        {
            ranges?.Add(new MatchRange(0, token.Length));
            // Prefer targets the token covers more of ("read" ranks README above readme-old-backup).
            return Prefix + token.Length * 100 / targetLower.Length;
        }

        if (index > 0)
        {
            // Look for an occurrence at a word start, which beats the first raw occurrence.
            var at = index;
            while (at >= 0 && !IsWordStart(target, at)) at = targetLower.IndexOf(token, at + 1, StringComparison.Ordinal);
            if (at > 0)
            {
                ranges?.Add(new MatchRange(at, token.Length));
                return WordSubstring + token.Length * 100 / targetLower.Length;
            }

            ranges?.Add(new MatchRange(index, token.Length));
            return Substring + token.Length * 100 / targetLower.Length;
        }

        return fuzzy ? Subsequence(token, target, targetLower, ranges) : 0;
    }

    /// <summary>Convenience overload for callers without a pre-lowered target.</summary>
    public static int Score(string token, string target, bool fuzzy = true, List<MatchRange>? ranges = null) =>
        Score(token.ToLowerInvariant(), target, target.ToLowerInvariant(), fuzzy, ranges);

    /// <summary>
    /// Every token must match (AND). Scores are summed. Ranges are merged and sorted.
    /// </summary>
    public static int ScoreAll(IReadOnlyList<string> tokens, string target, string targetLower, bool fuzzy, List<MatchRange>? ranges = null)
    {
        var total = 0;
        foreach (var token in tokens)
        {
            var s = Score(token, target, targetLower, fuzzy, ranges);
            if (s == 0) return 0;
            total += s;
        }

        if (ranges is { Count: > 1 }) Normalize(ranges);
        return total;
    }

    public static bool IsWordStart(string s, int i)
    {
        if (i <= 0) return true;
        var prev = s[i - 1];
        var c = s[i];
        if (prev is ' ' or '/' or '\\' or '.' or '_' or '-' or '(' or '[' or ':' or ',') return true;
        if (char.IsLower(prev) && char.IsUpper(c)) return true;
        return char.IsLetter(prev) != char.IsLetter(c) && char.IsLetterOrDigit(c) && char.IsLetterOrDigit(prev);
    }

    private static int Subsequence(string token, string target, string targetLower, List<MatchRange>? ranges)
    {
        // Quick reject: every character must appear in order.
        var t = 0;
        for (var i = 0; i < targetLower.Length && t < token.Length; i++)
        {
            if (targetLower[i] == token[t]) t++;
        }

        if (t < token.Length) return 0;

        // Greedy match that, for each token character, prefers the next word-start occurrence
        // when one exists before the end of what remains feasible.
        var score = FuzzyBase;
        var pos = 0;
        var previous = -2;
        var firstRange = ranges?.Count ?? 0;
        for (t = 0; t < token.Length; t++)
        {
            var c = token[t];
            var plain = targetLower.IndexOf(c, pos);
            if (plain < 0) return 0;
            var chosen = plain;
            if (plain != previous + 1)
            {
                // Try a word-start occurrence that still leaves room for the rest of the token.
                var candidate = plain;
                while (candidate >= 0 && !IsWordStart(target, candidate)) candidate = targetLower.IndexOf(c, candidate + 1);
                if (candidate >= 0 && CanFinish(token, t + 1, targetLower, candidate + 1)) chosen = candidate;
            }

            if (chosen == previous + 1) score += 6;
            else if (previous >= 0) score -= Math.Min(6, chosen - previous - 1);
            if (IsWordStart(target, chosen)) score += 8;
            if (chosen == 0) score += 6;

            if (ranges is not null)
            {
                if (ranges.Count > firstRange && ranges[^1].Start + ranges[^1].Length == chosen)
                {
                    ranges[^1] = ranges[^1] with { Length = ranges[^1].Length + 1 };
                }
                else
                {
                    ranges.Add(new MatchRange(chosen, 1));
                }
            }

            previous = chosen;
            pos = chosen + 1;
        }

        // Shorter targets are better candidates for the same subsequence.
        score -= Math.Min(30, (targetLower.Length - token.Length) / 4);
        return Math.Clamp(score, 1, Substring - 1);
    }

    private static bool CanFinish(string token, int from, string targetLower, int pos)
    {
        for (var t = from; t < token.Length; t++)
        {
            pos = targetLower.IndexOf(token[t], pos);
            if (pos < 0) return false;
            pos++;
        }

        return true;
    }

    /// <summary>Sorts and merges overlapping or touching ranges.</summary>
    public static void Normalize(List<MatchRange> ranges)
    {
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = 0;
        for (var i = 1; i < ranges.Count; i++)
        {
            var last = ranges[merged];
            var r = ranges[i];
            if (r.Start <= last.Start + last.Length)
            {
                var end = Math.Max(last.Start + last.Length, r.Start + r.Length);
                ranges[merged] = new MatchRange(last.Start, end - last.Start);
            }
            else
            {
                ranges[++merged] = r;
            }
        }

        ranges.RemoveRange(merged + 1, ranges.Count - merged - 1);
    }

    /// <summary>Splits a query into lower-case tokens on whitespace.</summary>
    public static string[] Tokenize(string? query) =>
        string.IsNullOrWhiteSpace(query)
            ? []
            : query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
