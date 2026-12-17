namespace SotoLabs.BlogBuilder;

/// <summary>Error codes, so a failing build says exactly what is wrong (see docs/blog/README.md).</summary>
internal static class Codes
{
    public const string FrontMatter = "BLOG001";      // missing or unclosed --- block
    public const string Yaml = "BLOG002";             // YAML syntax, or not key: value pairs
    public const string UnknownKey = "BLOG003";       // a key the blog does not know (typo protection)
    public const string Required = "BLOG004";         // title, slug, date or summary missing
    public const string Value = "BLOG005";            // wrong type (e.g. draft: maybe)
    public const string Slug = "BLOG006";             // slug format
    public const string Date = "BLOG007";             // date format or impossible date
    public const string DuplicateSlug = "BLOG008";
    public const string Tags = "BLOG009";
    public const string UnsafeUrl = "BLOG010";        // javascript:, data:, protocol-relative, ...
    public const string BrokenLink = "BLOG011";       // missing image/file, unknown or unpublished post
    public const string AltText = "BLOG012";
    public const string Placeholder = "BLOG013";      // TODO left in a published post's title or summary
    public const string Layout = "BLOG014";           // a post must be posts/<folder>/index.md
    public const string FutureDate = "BLOG015";       // warning only
    public const string Output = "BLOG016";           // output folder problems
}

internal enum Severity { Error, Warning }

/// <param name="Line">1-based line in <paramref name="File"/>; 0 when the problem is about the whole file.</param>
internal sealed record BlogDiagnostic(Severity Severity, string File, int Line, int Column, string Code, string Message)
{
    /// <summary>MSBuild's canonical format, so the build lists the error against the offending file.</summary>
    public string Format(string? relativeTo = null)
    {
        var file = relativeTo is null ? File : Path.GetRelativePath(relativeTo, File);
        if (file.StartsWith("..", StringComparison.Ordinal)) file = File; // outside the working folder: keep it absolute
        file = file.Replace('\\', '/');
        var position = Line > 0 ? $"({Line},{Math.Max(Column, 1)})" : "";
        var kind = Severity == Severity.Error ? "error" : "warning";
        return $"{file}{position}: {kind} {Code}: {Message}";
    }

    public override string ToString() => Format();
}

internal sealed class DiagnosticBag
{
    private readonly List<BlogDiagnostic> items = [];

    public IReadOnlyList<BlogDiagnostic> Items => items;

    public bool HasErrors => items.Any(d => d.Severity == Severity.Error);

    public IEnumerable<BlogDiagnostic> Errors => items.Where(d => d.Severity == Severity.Error);

    public void Error(string file, int line, int column, string code, string message) =>
        items.Add(new BlogDiagnostic(Severity.Error, file, line, column, code, message));

    public void Warning(string file, int line, int column, string code, string message) =>
        items.Add(new BlogDiagnostic(Severity.Warning, file, line, column, code, message));
}
