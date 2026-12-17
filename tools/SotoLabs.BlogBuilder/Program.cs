using System.Globalization;
using SotoLabs.BlogBuilder;

// Command line for the SotoLabs blog (see docs/blog/README.md):
//   new "<title>" [--slug <slug>] [--date YYYY-MM-DD] [--tags "Blazor, .NET"]   create a draft from the weekly template
//   check [--content <dir>]                                                    validate every post, drafts included
//   build --content <dir> --out <dir> [--drafts]                               generate wwwroot/blog-data (run by the app's build)
return Cli.Run(args, Console.Out, Console.Error);

internal static class Cli
{
    private const string Usage = """
        Usage:
          dotnet run --project tools/SotoLabs.BlogBuilder -- new "<title>" [--slug <slug>] [--date YYYY-MM-DD] [--tags "Blazor, .NET"]
          dotnet run --project tools/SotoLabs.BlogBuilder -- check
          dotnet run --project tools/SotoLabs.BlogBuilder -- build --content <dir> --out <dir> [--drafts]
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            output.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        try
        {
            var options = ParseOptions(args.Skip(1), out var positional);
            return args[0] switch
            {
                "build" => Build(options, output, error),
                "check" => Check(options, output, error),
                "new" => New(options, positional, output, error),
                _ => UsageError(error, $"unknown command '{args[0]}'"),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return UsageError(error, ex.Message);
        }
    }

    private static int Build(Dictionary<string, string?> options, TextWriter output, TextWriter error)
    {
        var content = Required(options, "--content");
        var outDir = Required(options, "--out");
        var drafts = options.ContainsKey("--drafts");

        var result = BlogGenerator.Generate(content, drafts, DateOnly.FromDateTime(DateTime.Now));
        if (Report(result, error)) return 1;

        try
        {
            OutputSync.Sync(outDir, result.Files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            error.WriteLine($"{outDir}: error {Codes.Output}: {ex.Message}");
            return 1;
        }

        var published = result.Included.Count(p => !p.Draft);
        var previewDrafts = result.Included.Count(p => p.Draft);
        var line = $"Blog: {Plural(published, "post")} generated";
        if (drafts) line += $", plus {Plural(previewDrafts, "draft")} (draft preview build: do not deploy)";
        else if (result.DraftsSkipped > 0) line += $"; {Plural(result.DraftsSkipped, "draft")} left out";
        output.WriteLine(line + ".");
        return 0;
    }

    private static int Check(Dictionary<string, string?> options, TextWriter output, TextWriter error)
    {
        var content = Optional(options, "--content") ?? Path.Combine(RepositoryRoot(), "content", "blog", "posts");
        var result = BlogGenerator.Generate(content, includeDrafts: true, DateOnly.FromDateTime(DateTime.Now));
        if (Report(result, error)) return 1;
        var drafts = result.Included.Count(p => p.Draft);
        output.WriteLine($"Blog: {Plural(result.Included.Count - drafts, "published post")} and {Plural(drafts, "draft")} are valid.");
        return 0;
    }

    private static int New(Dictionary<string, string?> options, List<string> positional, TextWriter output, TextWriter error)
    {
        if (positional.Count != 1) return UsageError(error, "new needs exactly one title, in quotes");
        var root = RepositoryRoot();
        var date = Optional(options, "--date") is { } d
            ? DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : DateOnly.FromDateTime(DateTime.Now);
        var tags = (Optional(options, "--tags") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        var file = NewPostCommand.Run(new NewPostCommand.Options(
            positional[0],
            Optional(options, "--slug"),
            date,
            tags,
            Optional(options, "--content") ?? Path.Combine(root, "content", "blog", "posts"),
            Optional(options, "--template") ?? Path.Combine(root, "docs", "blog", "templates", "weekly-note.md")), error);
        if (file is null) return 1;

        output.WriteLine($"Created {Path.GetRelativePath(Environment.CurrentDirectory, file).Replace('\\', '/')} (draft: true).");
        output.WriteLine("Preview it:  dotnet run --project src/SotoLabs -p:BlogIncludeDrafts=true");
        output.WriteLine("Publish it:  set draft: false, then commit and merge to main.");
        return 0;
    }

    /// <returns>True if there were errors.</returns>
    private static bool Report(GenerationResult result, TextWriter error)
    {
        var cwd = Environment.CurrentDirectory;
        foreach (var diagnostic in result.Diagnostics.Items) error.WriteLine(diagnostic.Format(cwd));
        return result.Diagnostics.HasErrors;
    }

    private static Dictionary<string, string?> ParseOptions(IEnumerable<string> args, out List<string> positional)
    {
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        positional = [];
        using var e = args.GetEnumerator();
        while (e.MoveNext())
        {
            var arg = e.Current;
            if (arg == "--drafts") options[arg] = null;
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (!e.MoveNext()) throw new ArgumentException($"{arg} needs a value");
                options[arg] = e.Current;
            }
            else positional.Add(arg);
        }
        return options;
    }

    private static string Required(Dictionary<string, string?> options, string name) =>
        Optional(options, name) ?? throw new ArgumentException($"{name} is required");

    private static string? Optional(Dictionary<string, string?> options, string name) =>
        options.TryGetValue(name, out var value) ? value : null;

    /// <summary>The folder with SotoLabs.slnx, found from the current directory upwards.</summary>
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SotoLabs.slnx"))) return dir.FullName;
        }
        throw new ArgumentException("run this from inside the SotoLabs repository (no SotoLabs.slnx found above the current folder)");
    }

    private static int UsageError(TextWriter error, string message)
    {
        error.WriteLine($"error: {message}");
        error.WriteLine(Usage);
        return 2;
    }

    private static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
