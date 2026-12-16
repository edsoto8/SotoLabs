using System.Diagnostics;
using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>What to search, where, and how.</summary>
public sealed class SearchRequest
{
    public string Query { get; init; } = "";
    public SearchScope Scope { get; init; } = SearchScope.Subtree;
    public string BaseRootId { get; init; } = "";
    public string BasePath { get; init; } = "";

    /// <summary>All mounted locations; only connected ones are searched, the rest are reported as skipped.</summary>
    public IReadOnlyList<MountedLocation> Roots { get; init; } = [];

    /// <summary>For <see cref="SearchScope.CurrentFolder"/>: the entries of the current folder.</summary>
    public IReadOnlyList<FileEntry>? CurrentItems { get; init; }

    /// <summary>Folder names not descended into during live scans.</summary>
    public IReadOnlyCollection<string> Exclusions { get; init; } = [];

    public bool Fuzzy { get; init; } = true;
    public int Concurrency { get; init; } = 6;
    public int BatchSize { get; init; } = 2000;
    public int ResultLimit { get; init; } = 5000;

    /// <summary>Use an existing metadata index when one covers the location.</summary>
    public bool UseIndex { get; init; } = true;

    /// <summary>Search inside text files instead of names.</summary>
    public bool Content { get; init; }

    public ContentOptions ContentOptions { get; init; } = new();

    /// <summary>Clock for date operators (tests).</summary>
    public DateTimeOffset? Now { get; init; }
}

/// <summary>
/// Runs name/metadata and content searches incrementally. Everything happens in the browser on the
/// files the user mounted; nothing is sent anywhere. Each location's coverage is reported (index,
/// live scan, or skipped) so results never imply that more was searched than actually was.
/// </summary>
public sealed class FileSearchService(IReadOnlyFileSystem fs, FileIndexService index)
{
    /// <summary>Minimum time between <see cref="SearchRun.Changed"/> notifications while running.</summary>
    public static readonly TimeSpan NotifyInterval = TimeSpan.FromMilliseconds(120);

    /// <summary>Entries evaluated between yields to the UI during in-memory scans.</summary>
    public const int YieldEvery = 4000;

    public const int ContentBatch = 16;

    public SearchRun Start(SearchRequest request)
    {
        var run = new SearchRun
        {
            Query = request.Query,
            Scope = request.Scope,
            BaseRootId = request.BaseRootId,
            BasePath = request.BasePath,
            Content = request.Content,
            ResultLimit = request.ResultLimit,
        };
        run.Completion = ExecuteAsync(run, request);
        return run;
    }

    public static void Cancel(SearchRun? run)
    {
        if (run is null || !run.IsRunning) return;
        try
        {
            run.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task ExecuteAsync(SearchRun run, SearchRequest request)
    {
        await Task.Yield();
        var context = new RunContext(run, request);
        try
        {
            context.Prepare();
            if (context.Failed)
            {
                Finish(run, SearchStatus.Failed);
                return;
            }

            if (request.Scope == SearchScope.CurrentFolder)
            {
                await SearchItemsAsync(context);
            }
            else
            {
                var roots = request.Scope == SearchScope.AllLocations
                    ? request.Roots
                    : request.Roots.Where(r => r.Id == request.BaseRootId).ToList();
                if (roots.Count == 0 && request.Scope == SearchScope.Subtree)
                {
                    run.Errors.Add("The folder to search is not in a mounted location.");
                    context.Incomplete = true;
                }

                foreach (var root in roots)
                {
                    if (context.Token.IsCancellationRequested || context.Stopped) break;
                    var basePath = request.Scope == SearchScope.Subtree ? request.BasePath : "";
                    await SearchRootAsync(context, root, basePath);
                }
            }

            var status = context.Token.IsCancellationRequested ? SearchStatus.Cancelled
                : context.Incomplete || run.LimitReached || run.Coverage.Any(c => !c.Complete) ? SearchStatus.Partial
                : SearchStatus.Complete;
            Finish(run, status);
        }
        catch (OperationCanceledException)
        {
            Finish(run, SearchStatus.Cancelled);
        }
        catch (Exception ex) when (ex is Microsoft.JSInterop.JSException or InvalidOperationException)
        {
            run.Errors.Add($"Search failed: {ex.Message}");
            Finish(run, run.Results.Count > 0 ? SearchStatus.Partial : SearchStatus.Failed);
        }
    }

    private static void Finish(SearchRun run, SearchStatus status)
    {
        SortResults(run);
        run.Status = status;
        run.FinishedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        run.NotifyChanged();
    }

    /// <summary>Best first; ties by name (natural) then path for a deterministic order.</summary>
    private static void SortResults(SearchRun run)
    {
        var scores = run.Scores;
        run.Results.Sort((a, b) =>
        {
            var c = scores.GetValueOrDefault(b).CompareTo(scores.GetValueOrDefault(a));
            if (c != 0) return c;
            c = NaturalComparer.Instance.Compare(a.Name, b.Name);
            return c != 0 ? c : string.CompareOrdinal(a.Path, b.Path);
        });
    }

    // ---- current folder ----------------------------------------------------------------------

    private async Task SearchItemsAsync(RunContext ctx)
    {
        var items = ctx.Request.CurrentItems ?? [];
        var rootName = ctx.Request.Roots.FirstOrDefault(r => r.Id == ctx.Request.BaseRootId)?.DisplayName ?? "Current folder";
        var coverage = new SearchCoverage { RootId = ctx.Request.BaseRootId, RootName = rootName, Method = "listing", Note = "Current folder only (not subfolders)" };
        ctx.Run.Coverage.Add(coverage);
        var n = 0;
        foreach (var e in items)
        {
            ctx.Token.ThrowIfCancellationRequested();
            coverage.Scanned++;
            ctx.Run.Scanned++;
            if (ctx.Content) ctx.QueueContent(e);
            else ctx.Consider(e, e.Name.ToLowerInvariant(), null);
            if (ctx.Stopped) break;
            if (++n % YieldEvery == 0) await ctx.YieldAsync();
        }

        if (ctx.Content) await FlushContentAsync(ctx, ctx.Request.BaseRootId, force: true);
        coverage.Complete = !ctx.Run.LimitReached;
    }

    // ---- one mounted location ----------------------------------------------------------------

    private async Task SearchRootAsync(RunContext ctx, MountedLocation root, string basePath)
    {
        var coverage = new SearchCoverage { RootId = root.Id, RootName = root.DisplayName };
        ctx.Run.Coverage.Add(coverage);
        if (!root.IsAvailable)
        {
            coverage.Method = "skipped";
            coverage.Note = root.Status switch
            {
                MountStatus.NeedsPermission => "Permission needed — not searched",
                MountStatus.Unavailable => "Unavailable — not searched",
                MountStatus.Denied => "Access denied — not searched",
                _ => "Not connected — not searched",
            };
            ctx.Run.NotifyChanged();
            return;
        }

        IndexedLocation? indexed = null;
        if (ctx.Request.UseIndex && !ctx.Content && index.HasIndex(root.Id) && !index.IsBuilding(root.Id))
        {
            indexed = await index.LoadAsync(root.Id);
            // A base folder inside a skipped folder (e.g. node_modules) is not in the index: scan it live.
            if (indexed is not null && indexed.ExcludesPath(basePath)) indexed = null;
        }

        if (indexed is not null) await SearchIndexAsync(ctx, indexed, basePath, coverage);
        else await SearchLiveAsync(ctx, root.Id, basePath, coverage);
    }

    private async Task SearchIndexAsync(RunContext ctx, IndexedLocation indexed, string basePath, SearchCoverage coverage)
    {
        coverage.Method = "index";
        coverage.IndexBuiltAt = indexed.BuiltAt;
        var status = index.Status(indexed.RootId);
        var notes = new List<string>();
        if (status.State == IndexState.Stale) notes.Add("index may be out of date");
        if (indexed.Excluded > 0) notes.Add($"{indexed.Excluded:N0} excluded folders not indexed");
        if (indexed.Errors > 0) notes.Add($"{indexed.Errors:N0} folders could not be read when indexing");
        coverage.Note = notes.Count > 0 ? string.Join("; ", notes) : null;
        coverage.Errors = indexed.Errors;
        coverage.Excluded = indexed.Excluded;

        for (var i = 0; i < indexed.Count; i++)
        {
            if ((i + 1) % YieldEvery == 0)
            {
                ctx.Token.ThrowIfCancellationRequested();
                await ctx.YieldAsync();
            }

            var e = indexed.Entries[i];
            if (basePath.Length > 0 && (e.ParentPath.Length < basePath.Length || !EntryPath.IsWithin(e.ParentPath, basePath))) continue;
            coverage.Scanned++;
            ctx.Run.Scanned++;
            ctx.Consider(e, indexed.NameLower(i), null);
            if (ctx.Stopped) break;
        }

        // Exclusions and read errors are part of the index's coverage: be explicit when they mattered.
        coverage.Complete = indexed.Complete && indexed.Excluded == 0 && !ctx.Run.LimitReached;
        ctx.Run.NotifyChanged();
    }

    private async Task SearchLiveAsync(RunContext ctx, string rootId, string basePath, SearchCoverage coverage)
    {
        coverage.Method = "live";
        var options = new WalkOptions
        {
            Exclusions = ctx.Request.Exclusions,
            // Results show sizes and dates; size/date filters and the content size cap need them too.
            IncludeMetadata = true,
            BatchSize = ctx.Request.BatchSize,
            Concurrency = ctx.Request.Concurrency,
        };
        var truncated = false;
        var errorPaths = new List<string>();
        await foreach (var batch in fs.WalkAsync(rootId, basePath, options, ctx.Token))
        {
            foreach (var e in batch.Entries)
            {
                coverage.Scanned++;
                ctx.Run.Scanned++;
                if (ctx.Content) ctx.QueueContent(e);
                else ctx.Consider(e, e.Name.ToLowerInvariant(), null);
                if (ctx.Stopped) break;
            }

            if (ctx.Content) await FlushContentAsync(ctx, rootId, force: false);
            coverage.Errors = batch.ErrorCount;
            coverage.Excluded = batch.Excluded;
            if (errorPaths.Count < 20) errorPaths.AddRange(batch.ErrorPaths.Take(20 - errorPaths.Count));
            truncated |= batch.Truncated;
            ctx.MaybeNotify();
            if (ctx.Stopped || ctx.Token.IsCancellationRequested) break;
        }

        ctx.Token.ThrowIfCancellationRequested();
        if (ctx.Content) await FlushContentAsync(ctx, rootId, force: true);

        var notes = new List<string>();
        if (coverage.Excluded > 0) notes.Add($"{coverage.Excluded:N0} excluded folders skipped ({string.Join(", ", ctx.Request.Exclusions.Take(6))})");
        if (coverage.Errors > 0) notes.Add($"{coverage.Errors:N0} folders could not be read");
        if (ctx.Content && ctx.SkippedLarge > 0) notes.Add($"{ctx.SkippedLarge:N0} files over {ctx.Request.ContentOptions.MaxFileBytes / 1024:N0} KB skipped");
        if (ctx.Content && ctx.FileCapHit) notes.Add($"stopped after reading {ctx.Request.ContentOptions.MaxFiles:N0} files");
        coverage.Note = notes.Count > 0 ? string.Join("; ", notes) : null;
        coverage.Complete = coverage.Errors == 0 && coverage.Excluded == 0 && !truncated && !ctx.Stopped && !ctx.Run.LimitReached
                            && !(ctx.Content && (ctx.SkippedLarge > 0 || ctx.FileCapHit || ctx.TruncatedReads > 0 || ctx.ContentTimedOut));
        if (errorPaths.Count > 0) ctx.Run.Errors.Add($"Could not read: {string.Join(", ", errorPaths.Take(5))}{(errorPaths.Count > 5 ? ", …" : "")}");
    }

    // ---- content search ----------------------------------------------------------------------

    private async Task FlushContentAsync(RunContext ctx, string rootId, bool force)
    {
        while (ctx.PendingContent.Count >= ContentBatch || (force && ctx.PendingContent.Count > 0))
        {
            ctx.Token.ThrowIfCancellationRequested();
            if (ctx.Stopped)
            {
                ctx.PendingContent.Clear();
                return;
            }

            var take = Math.Min(ContentBatch, ctx.PendingContent.Count);
            var remaining = ctx.Request.ContentOptions.MaxFiles - ctx.Run.FilesRead;
            if (remaining <= 0)
            {
                ctx.FileCapHit = true;
                ctx.Stopped = true;
                ctx.PendingContent.Clear();
                return;
            }

            take = Math.Min(take, remaining);
            var files = ctx.PendingContent.GetRange(0, take);
            ctx.PendingContent.RemoveRange(0, take);
            var texts = await fs.ReadTextBatchAsync(rootId, files.Select(f => f.Path).ToList(), ctx.Request.ContentOptions.MaxFileBytes, ctx.Token);
            for (var i = 0; i < files.Count && i < texts.Count; i++)
            {
                var file = files[i];
                var read = texts[i];
                ctx.Run.FilesRead++;
                if (!read.Ok)
                {
                    ctx.ReadErrors++;
                    continue;
                }

                if (read.Binary) continue;
                if (read.Truncated) ctx.TruncatedReads++;
                if (file.Size is null)
                {
                    file.Size = read.Size;
                    file.ModifiedMs = read.ModifiedMs;
                }

                var matches = ctx.Matcher!.FindMatches(read.Text, ctx.Request.ContentOptions.MaxMatchesPerFile);
                if (ctx.Matcher.TimedOut) ctx.ContentTimedOut = true;
                if (matches.Count == 0) continue;
                ctx.Add(file, 1000 + Math.Min(matches.Count, 50) * 10);
                ctx.Run.Matches[file] = matches;
                if (ctx.Stopped) break;
            }

            ctx.MaybeNotify();
        }
    }

    /// <summary>State of one execution.</summary>
    private sealed class RunContext(SearchRun run, SearchRequest request)
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long lastNotify;

        public SearchRun Run { get; } = run;
        public SearchRequest Request { get; } = request;
        public CancellationToken Token => Run.Cancellation.Token;
        public SearchQuery Filter { get; private set; } = SearchQuery.Parse("");
        public bool Content => Request.Content;
        public ContentMatcher? Matcher { get; private set; }
        public List<FileEntry> PendingContent { get; } = [];
        public bool Failed { get; private set; }
        public bool Stopped { get; set; }
        public bool Incomplete { get; set; }
        public int SkippedLarge { get; private set; }
        public int TruncatedReads { get; set; }
        public int ReadErrors { get; set; }
        public bool FileCapHit { get; set; }
        public bool ContentTimedOut { get; set; }

        public void Prepare()
        {
            if (!Content)
            {
                Filter = SearchQuery.Parse(Request.Query, Request.Now, Request.Fuzzy);
                Run.Errors.AddRange(Filter.Errors);
                return;
            }

            // Content search: operators filter which files are read; the remaining text is the pattern.
            var (operators, text) = SplitOperators(Request.Query);
            Filter = SearchQuery.Parse(operators, Request.Now, Request.Fuzzy);
            Run.Errors.AddRange(Filter.Errors);
            var pattern = string.IsNullOrEmpty(Request.ContentOptions.Pattern) ? text : Request.ContentOptions.Pattern;
            var options = new ContentOptions
            {
                Pattern = pattern,
                Regex = Request.ContentOptions.Regex,
                MatchCase = Request.ContentOptions.MatchCase,
                WholeWord = Request.ContentOptions.WholeWord,
                MaxFileBytes = Request.ContentOptions.MaxFileBytes,
                MaxFiles = Request.ContentOptions.MaxFiles,
                MaxMatchesPerFile = Request.ContentOptions.MaxMatchesPerFile,
            };
            Matcher = ContentMatcher.Create(options, out var error);
            if (Matcher is null)
            {
                Run.Errors.Add(error ?? "Invalid search.");
                Failed = true;
            }
        }

        public void Consider(FileEntry e, string nameLower, string? pathLower)
        {
            var score = Filter.Evaluate(e, nameLower, pathLower);
            if (score > 0) Add(e, score);
        }

        public void QueueContent(FileEntry e)
        {
            if (e.IsDirectory || !FileKinds.IsText(e.Extension, e.Name)) return;
            if (!Filter.PassesFilters(e)) return;
            if (e.Size is { } size && size > Request.ContentOptions.MaxFileBytes)
            {
                SkippedLarge++;
                return;
            }

            PendingContent.Add(e);
        }

        public void Add(FileEntry e, int score)
        {
            if (Run.Results.Count >= Request.ResultLimit)
            {
                Run.LimitReached = true;
                Stopped = true;
                return;
            }

            Run.Results.Add(e);
            Run.Scores[e] = score;
            MaybeNotify();
        }

        public void MaybeNotify()
        {
            var now = clock.ElapsedMilliseconds;
            if (now - lastNotify < NotifyInterval.TotalMilliseconds) return;
            lastNotify = now;
            SortResults(Run);
            Run.NotifyChanged();
        }

        public async Task YieldAsync()
        {
            await Task.Yield();
            MaybeNotify();
        }
    }

    /// <summary>Separates operator tokens (ext:, path:, ...) from free text, keeping quoted phrases intact.</summary>
    public static (string Operators, string Text) SplitOperators(string query)
    {
        var ops = new List<string>();
        var text = new List<string>();
        foreach (var token in Tokens(query))
        {
            var t = token.StartsWith('-') ? token[1..] : token;
            var colon = t.IndexOf(':');
            if (colon > 0 && SearchQuery.Operators.Contains(t[..colon].ToLowerInvariant())) ops.Add(token);
            else text.Add(token);
        }

        var joined = string.Join(' ', text);
        if (joined.Length >= 2 && joined[0] == '"' && joined[^1] == '"' && joined.Count(c => c == '"') == 2) joined = joined[1..^1];
        return (string.Join(' ', ops), joined);
    }

    private static IEnumerable<string> Tokens(string text)
    {
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (current.Length > 0) yield return current.ToString();
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0) yield return current.ToString();
    }
}
