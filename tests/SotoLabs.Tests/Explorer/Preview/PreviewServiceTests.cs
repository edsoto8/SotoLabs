using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Preview;

public class PreviewServiceTests
{
    private const string Root = "r1";
    private readonly InMemoryFileSystem fs = new();
    private readonly PreviewService service;

    public PreviewServiceTests()
    {
        fs.AddRoot(Root)
            .AddFile(Root, "src/Program.cs", "using System;\nclass Program\n{\n}\n", modifiedMs: 1_700_000_000_000)
            .AddFile(Root, "data/people.csv", "id;name\n1;Ada\n2;Grace\n")
            .AddFile(Root, "data/people.tsv", "id\tname\n1\tAda\n")
            .AddFile(Root, "site/index.html", "<script>alert(1)</script><h1>Hi</h1>")
            .AddFile(Root, "img/logo.svg", "<svg onload=\"alert(1)\"></svg>")
            .AddFile(Root, "img/photo.png", "", size: 1234)
            .AddFile(Root, "docs/manual.pdf", "", size: 99)
            .AddFile(Root, "media/song.mp3", "")
            .AddFile(Root, "media/clip.mp4", "")
            .AddFile(Root, "archive.zip", "", size: 4096)
            .AddFile(Root, "notes.txt", new string('x', 3000))
            .AddBinary(Root, "weird.txt", [0x41, 0x00, 0x42])
            .AddFile(Root, "config.yaml", "a: 1\n");
        service = new PreviewService(fs);
    }

    private static FileEntry Entry(string path, bool dir = false) => new(Root, EntryPath.Parent(path), EntryPath.Name(path), dir);

    private Task<PreviewContent> Load(string path, long maxBytes = 2 * 1024 * 1024) =>
        service.LoadAsync(Entry(path), new PreviewOptions { MaxTextBytes = maxBytes }, "owner1");

    [Fact]
    public async Task Text_file_returns_text_language_and_line_count()
    {
        var c = await Load("src/Program.cs");
        Assert.True(c.Ok);
        Assert.Equal(PreviewKind.Text, c.Kind);
        Assert.StartsWith("using System;", c.Text);
        Assert.Equal("csharp", c.Language);
        Assert.Equal(4, c.LineCount);
        Assert.False(c.Truncated);
        Assert.Equal(1_700_000_000_000, c.ModifiedMs);
        Assert.False(c.IsUnsupported);
    }

    [Fact]
    public async Task Large_text_is_truncated_at_the_limit()
    {
        var c = await Load("notes.txt", maxBytes: 1024);
        Assert.True(c.Truncated);
        Assert.Equal(1024, c.Text!.Length);
        Assert.Equal(1024, c.BytesShown);
        Assert.Equal(3000, c.Size);
    }

    [Fact]
    public async Task Binary_content_in_a_text_file_is_unsupported()
    {
        var c = await Load("weird.txt");
        Assert.True(c.Ok);
        Assert.True(c.Binary);
        Assert.True(c.IsUnsupported);
        Assert.Null(c.Text);
    }

    [Fact]
    public async Task Csv_is_parsed_with_sniffed_delimiter()
    {
        var c = await Load("data/people.csv");
        Assert.Equal(PreviewKind.Csv, c.Kind);
        Assert.NotNull(c.Csv);
        Assert.Equal(';', c.Csv!.Delimiter);
        Assert.Equal(["id", "name"], c.Csv.Headers);
        Assert.Equal(2, c.Csv.RowCount);
    }

    [Fact]
    public async Task Tsv_uses_tab()
    {
        var c = await Load("data/people.tsv");
        Assert.Equal('\t', c.Csv!.Delimiter);
    }

    [Fact]
    public async Task Csv_row_limit_comes_from_options()
    {
        fs.AddFile(Root, "big.csv", "n\n" + string.Join("\n", Enumerable.Range(1, 50)));
        var c = await service.LoadAsync(Entry("big.csv"), new PreviewOptions { CsvMaxRows = 5 }, "o");
        Assert.Equal(5, c.Csv!.RowCount);
        Assert.True(c.Csv.Truncated);
    }

    [Theory]
    [InlineData("site/index.html", "html")]
    [InlineData("img/logo.svg", "xml")]
    [InlineData("config.yaml", "yaml")]
    public async Task Markup_is_previewed_as_source_text(string path, string language)
    {
        var c = await Load(path);
        Assert.Equal(PreviewKind.Text, c.Kind);
        Assert.Null(c.Url);
        Assert.Equal(language, c.Language);
    }

    [Theory]
    [InlineData("img/photo.png", PreviewKind.Image)]
    [InlineData("docs/manual.pdf", PreviewKind.Pdf)]
    [InlineData("media/song.mp3", PreviewKind.Audio)]
    [InlineData("media/clip.mp4", PreviewKind.Video)]
    public async Task Binary_previews_use_object_urls(string path, PreviewKind kind)
    {
        var c = await Load(path);
        Assert.True(c.Ok);
        Assert.Equal(kind, c.Kind);
        Assert.StartsWith("blob:", c.Url);
        Assert.Null(c.Text);
    }

    [Fact]
    public async Task Release_releases_the_owner()
    {
        await Load("img/photo.png");
        await service.ReleaseAsync("owner1");
        Assert.Contains("owner1", fs.ReleasedOwners);
    }

    [Fact]
    public async Task Unsupported_type_reports_metadata_only()
    {
        var c = await Load("archive.zip");
        Assert.True(c.Ok);
        Assert.Equal(PreviewKind.None, c.Kind);
        Assert.True(c.IsUnsupported);
        Assert.Equal(4096, c.Size);
    }

    [Fact]
    public async Task Missing_file_is_an_error()
    {
        var c = await Load("gone.txt");
        Assert.False(c.Ok);
        Assert.Equal(FsErrorKind.NotFound, c.ErrorKind);
        Assert.Equal("The file no longer exists.", c.ErrorText);
    }

    [Fact]
    public async Task Missing_image_is_an_error()
    {
        var c = await Load("img/gone.png");
        Assert.False(c.Ok);
        Assert.Equal(PreviewKind.Image, c.Kind);
    }

    [Fact]
    public async Task Missing_unsupported_file_is_an_error()
    {
        var c = await Load("gone.zip");
        Assert.False(c.Ok);
        Assert.Equal(FsErrorKind.NotFound, c.ErrorKind);
    }

    [Fact]
    public async Task Folder_needs_no_loading()
    {
        var c = await service.LoadAsync(Entry("src", dir: true), new PreviewOptions(), "o");
        Assert.True(c.Ok);
        Assert.Equal(PreviewKind.None, c.Kind);
    }

    [Fact]
    public async Task Cancelled_load_reports_cancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var c = await service.LoadAsync(Entry("src/Program.cs"), new PreviewOptions(), "o", cts.Token);
        // The in-memory file system ignores the token, so either outcome is valid; it must not throw.
        Assert.True(c.Ok || c.ErrorKind == FsErrorKind.Cancelled);
    }

    [Fact]
    public void Permission_error_text_suggests_reconnecting()
    {
        var c = PreviewContent.Failed(PreviewKind.Text, FsErrorKind.PermissionDenied, null);
        Assert.Contains("reconnect", c.ErrorText);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("a", 1)]
    [InlineData("a\n", 1)]
    [InlineData("a\nb", 2)]
    [InlineData("a\r\nb\r\n", 2)]
    [InlineData("a\rb\rc", 3)]
    [InlineData("\n\n", 2)]
    public void Counts_lines(string text, int expected) => Assert.Equal(expected, PreviewService.CountLines(text));

    [Theory]
    [InlineData("cs", "x.cs", "csharp")]
    [InlineData("ts", "x.ts", "js")]
    [InlineData("json", "x.json", "json")]
    [InlineData("sql", "x.sql", "sql")]
    [InlineData("csproj", "x.csproj", "xml")]
    [InlineData("md", "x.md", "markdown")]
    [InlineData("ps1", "x.ps1", "powershell")]
    [InlineData("py", "x.py", "python")]
    [InlineData("sh", "x.sh", "shell")]
    [InlineData("", "Dockerfile", "shell")]
    [InlineData("css", "x.css", "css")]
    [InlineData("txt", "x.txt", "")]
    [InlineData("log", "x.log", "")]
    public void Maps_languages(string ext, string name, string expected) => Assert.Equal(expected, PreviewService.LanguageFor(ext, name));

    [Fact]
    public void Svg_is_text_not_image()
    {
        Assert.Equal(PreviewKind.Text, PreviewService.KindFor(Entry("a.svg")));
        Assert.Equal(PreviewKind.Image, PreviewService.KindFor(Entry("a.png")));
        Assert.Equal(PreviewKind.None, PreviewService.KindFor(Entry("dir", dir: true)));
    }

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(1023, "1,023 bytes")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(10L * 1024 * 1024, "10 MB")]
    [InlineData(150L * 1024 * 1024, "150 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3 GB")]
    public void Formats_sizes(long bytes, string expected) =>
        Assert.Equal(expected, PreviewFormat.Size(bytes).Replace('\u00A0', ' '));

    [Fact]
    public void Options_from_settings_use_kilobytes()
    {
        var o = PreviewOptions.From(new ExplorerSettings { PreviewMaxKb = 64 });
        Assert.Equal(64 * 1024, o.MaxTextBytes);
    }
}
