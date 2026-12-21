namespace SotoLabs.BlogBuilder.Tests;

public class ToolingTests
{
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SotoLabs.slnx"))) return dir.FullName;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void Repository_posts_are_valid_including_drafts()
    {
        // Guards the real content folder in CI, drafts included.
        var result = BlogGenerator.Generate(Path.Combine(RepositoryRoot(), "content", "blog", "posts"), includeDrafts: true);
        result.AssertNoErrors();
    }

    [Theory]
    [InlineData("What I learned building a CSV Explorer in Blazor", "what-i-learned-building-a-csv-explorer-in-blazor")]
    [InlineData("  .NET 10: what's new?  ", "net-10-what-s-new")]
    [InlineData("Café & Crème", "cafe-creme")]
    [InlineData("AI coding agents — week 3", "ai-coding-agents-week-3")]
    public void Slugs_from_titles(string title, string slug) => Assert.Equal(slug, Slugs.FromTitle(title));

    [Fact]
    public void Long_titles_make_slugs_within_the_limit()
    {
        var slug = Slugs.FromTitle(string.Join(' ', Enumerable.Repeat("lengthy", 30)));
        Assert.True(slug.Length <= 80);
        Assert.False(slug.EndsWith('-'));
        Assert.True(SotoLabs.Blog.Models.BlogPaths.IsValidSlug(slug));
    }

    [Fact]
    public void New_post_from_the_weekly_template_is_a_valid_draft()
    {
        using var content = new TestContent();
        var error = new StringWriter();
        var template = Path.Combine(RepositoryRoot(), "docs", "blog", "templates", "weekly-note.md");

        var file = NewPostCommand.Run(new NewPostCommand.Options("Week 1: \"Hello\" from SotoLabs", null, new DateOnly(2026, 12, 18), ["Blazor", "AI agents"],
            content.Posts, template), error);

        Assert.NotNull(file);
        Assert.Equal(Path.Combine(content.Posts, "2026-12-18-week-1-hello-from-sotolabs", "index.md"), file);
        var text = File.ReadAllText(file);
        Assert.Contains("title: \"Week 1: \\\"Hello\\\" from SotoLabs\"", text);
        Assert.Contains("tags: [\"Blazor\", \"AI agents\"]", text);
        Assert.Contains("## What I learned", text);
        Assert.Contains("## What I tried", text);
        Assert.Contains("## What I'm exploring next", text);

        var result = content.Generate(drafts: true);
        result.AssertNoErrors();
        var post = Assert.Single(result.Index().Posts);
        Assert.Equal("Week 1: \"Hello\" from SotoLabs", post.Title);
        Assert.True(post.Draft);

        // Flipping draft without writing the summary is caught.
        File.WriteAllText(file, text.Replace("draft: true", "draft: false"));
        content.Generate().Single(Codes.Placeholder);
    }

    [Fact]
    public void New_post_refuses_a_slug_that_exists()
    {
        using var content = new TestContent();
        content.ValidPost("taken");
        var template = Path.Combine(RepositoryRoot(), "docs", "blog", "templates", "weekly-note.md");
        var error = new StringWriter();

        Assert.Null(NewPostCommand.Run(new NewPostCommand.Options("Other title", "taken", new DateOnly(2026, 12, 18), [], content.Posts, template), error));
        Assert.Contains("already used", error.ToString());
    }

    [Fact]
    public void Sync_writes_changes_and_removes_stale_files()
    {
        using var content = new TestContent();
        var output = Path.Combine(content.Root, "out");

        // A preview build wrote a draft and its image...
        OutputSync.Sync(output, new Dictionary<string, byte[]>
        {
            ["index.json"] = "{\"a\":1}"u8.ToArray(),
            ["posts/draft.json"] = "{}"u8.ToArray(),
            ["assets/draft/pic.png"] = [1, 2, 3],
        });
        var indexTime = File.GetLastWriteTimeUtc(Path.Combine(output, "index.json"));
        Thread.Sleep(20);

        // ...the production build must remove them and leave unchanged files alone.
        var changes = OutputSync.Sync(output, new Dictionary<string, byte[]> { ["index.json"] = "{\"a\":1}"u8.ToArray() });

        Assert.Equal(new OutputSync.Changes(0, 2), changes);
        Assert.Equal(indexTime, File.GetLastWriteTimeUtc(Path.Combine(output, "index.json")));
        Assert.False(Directory.Exists(Path.Combine(output, "assets")));
        Assert.False(Directory.Exists(Path.Combine(output, "posts")));
    }

    [Fact]
    public void Sync_never_empties_a_folder_it_did_not_create()
    {
        using var content = new TestContent();
        var output = Path.Combine(content.Root, "precious");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "keep.txt"), "mine");

        Assert.Throws<InvalidOperationException>(() => OutputSync.Sync(output, new Dictionary<string, byte[]>()));
        Assert.True(File.Exists(Path.Combine(output, "keep.txt")));
    }

    [Fact]
    public void Sync_writes_only_the_generated_files()
    {
        // The whole output folder is published, so it must never hold anything else (no marker files).
        using var content = new TestContent();
        var output = Path.Combine(content.Root, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, ".blogbuilder"), "left by an earlier version");

        OutputSync.Sync(output, new Dictionary<string, byte[]> { ["index.json"] = "{}"u8.ToArray(), ["posts/a.json"] = "{}"u8.ToArray() });

        var files = Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(output, f).Replace('\\', '/')).Order();
        Assert.Equal(["index.json", "posts/a.json"], files);
    }

    [Fact]
    public void Cli_build_reports_errors_in_canonical_format_and_exits_nonzero()
    {
        using var content = new TestContent();
        content.ValidPost("one");
        content.Post("dupe", "title: T\nslug: one\ndate: 2026-12-17\nsummary: S");
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = Cli.Run(["build", "--content", content.Posts, "--out", Path.Combine(content.Root, "out")], output, error);

        Assert.Equal(1, exit);
        Assert.Matches(@"dupe[\\/]index\.md\(3,1\): error BLOG008: Duplicate slug 'one'", error.ToString());
        Assert.False(Directory.Exists(Path.Combine(content.Root, "out")));
    }
}
