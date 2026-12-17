namespace SotoLabs.BlogBuilder.Tests;

public class FrontMatterTests
{
    private static GenerationResult One(string frontMatter, string body = "Hello.")
    {
        using var content = new TestContent();
        content.Post("2026-12-17-post", frontMatter, body);
        return content.Generate();
    }

    [Fact]
    public void The_documented_example_is_valid()
    {
        using var content = new TestContent();
        content.Post("2026-12-17-building-a-csv-explorer-in-blazor", """
            title: "What I learned building a CSV Explorer in Blazor"
            slug: "building-a-csv-explorer-in-blazor"
            date: "2026-12-17"
            summary: "Notes on parsing pasted CSV, filtering rows, and keeping the UI responsive."
            tags: ["Blazor", ".NET", "SotoLabs"]
            draft: true
            """);

        var result = content.Generate(drafts: true);

        result.AssertNoErrors();
        Assert.True(Assert.Single(result.Index().Posts).Draft);
    }

    [Theory]
    [InlineData("title", "slug: s\ndate: 2026-12-17\nsummary: S")]
    [InlineData("slug", "title: T\ndate: 2026-12-17\nsummary: S")]
    [InlineData("date", "title: T\nslug: s\nsummary: S")]
    [InlineData("summary", "title: T\nslug: s\ndate: 2026-12-17")]
    public void Required_fields_must_be_present(string field, string frontMatter)
    {
        var error = One(frontMatter).Single(Codes.Required);
        Assert.Contains($"'{field}'", error.Message);
        Assert.EndsWith(Path.Combine("2026-12-17-post", "index.md"), error.File);
    }

    [Fact]
    public void Required_fields_cannot_be_empty()
    {
        var error = One("title: \"  \"\nslug: s\ndate: 2026-12-17\nsummary: S").Single(Codes.Required);
        Assert.Equal(2, error.Line);
    }

    [Theory]
    [InlineData("Has Spaces")]
    [InlineData("UPPER")]
    [InlineData("double--hyphen")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("under_score")]
    [InlineData("caf\u00e9")]
    [InlineData("../escape")]
    public void Invalid_slugs_are_rejected_on_their_line(string slug)
    {
        var error = One($"title: T\nslug: \"{slug}\"\ndate: 2026-12-17\nsummary: S").Single(Codes.Slug);
        Assert.Equal(3, error.Line); // line 1 is ---
        Assert.Contains(slug, error.Message);
    }

    [Fact]
    public void Slug_error_suggests_a_valid_slug()
    {
        var error = One("title: T\nslug: \"My Great Post\"\ndate: 2026-12-17\nsummary: S").Single(Codes.Slug);
        Assert.Contains("\"my-great-post\"", error.Message);
    }

    [Fact]
    public void Overlong_slug_is_rejected()
    {
        One($"title: T\nslug: {new string('a', 81)}\ndate: 2026-12-17\nsummary: S").Single(Codes.Slug);
    }

    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("12/17/2026")]
    [InlineData("2026-12-17T10:00:00")]
    [InlineData("2026-1-5")]
    [InlineData("next week")]
    public void Invalid_dates_are_rejected(string date)
    {
        var error = One($"title: T\nslug: s\ndate: \"{date}\"\nsummary: S").Single(Codes.Date);
        Assert.Equal(4, error.Line);
        Assert.Contains("YYYY-MM-DD", error.Message);
    }

    [Fact]
    public void Updated_must_not_be_before_the_date()
    {
        One("title: T\nslug: s\ndate: 2026-12-17\nupdated: 2026-12-01\nsummary: S").Single(Codes.Date);

        using var content = new TestContent();
        content.Post("p", "title: T\nslug: s\ndate: 2026-12-17\nupdated: 2026-12-20\nsummary: S");
        var result = content.Generate();
        result.AssertNoErrors();
        Assert.Equal(new DateOnly(2026, 12, 20), Assert.Single(result.Index().Posts).Updated);
    }

    [Fact]
    public void Unknown_key_is_an_error_with_a_hint()
    {
        // "drafts: true" must not silently publish a draft.
        var error = One("title: T\nslug: s\ndate: 2026-12-17\nsummary: S\ndrafts: true").Single(Codes.UnknownKey);
        Assert.Equal(6, error.Line);
        Assert.Contains("'drafts'", error.Message);
        Assert.Contains("Did you mean 'draft'?", error.Message);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("yes")]
    [InlineData("1")]
    public void Draft_must_be_true_or_false(string value)
    {
        One($"title: T\nslug: s\ndate: 2026-12-17\nsummary: S\ndraft: {value}").Single(Codes.Value);
    }

    [Fact]
    public void Tags_must_be_a_list()
    {
        One("title: T\nslug: s\ndate: 2026-12-17\nsummary: S\ntags: Blazor, .NET").Single(Codes.Tags);
        One("title: T\nslug: s\ndate: 2026-12-17\nsummary: S\ntags: [\"A\", \"a\"]").Single(Codes.Tags);
        One("title: T\nslug: s\ndate: 2026-12-17\nsummary: S\ntags: [\"\"]").Single(Codes.Tags);
    }

    [Fact]
    public void Block_style_tag_list_works()
    {
        using var content = new TestContent();
        content.Post("p", "title: T\nslug: s\ndate: 2026-12-17\nsummary: S\ntags:\n  - Blazor\n  - AI agents");
        var result = content.Generate();
        result.AssertNoErrors();
        Assert.Equal(["Blazor", "AI agents"], Assert.Single(result.Index().Posts).Tags);
    }

    [Fact]
    public void Malformed_yaml_reports_the_file_line()
    {
        var error = One("title: T\nslug: s\ndate: 2026-12-17\nsummary: \"unclosed\ntags: [a").Single(Codes.Yaml);
        Assert.True(error.Line >= 5, error.ToString());
    }

    [Fact]
    public void Non_mapping_front_matter_is_rejected()
    {
        One("- just\n- a list").Single(Codes.Yaml);
    }

    [Fact]
    public void Missing_front_matter_is_rejected()
    {
        using var content = new TestContent();
        Directory.CreateDirectory(Path.Combine(content.Posts, "p"));
        File.WriteAllText(Path.Combine(content.Posts, "p", "index.md"), "# Just markdown\n");
        Assert.Equal(1, content.Generate().Single(Codes.FrontMatter).Line);
    }

    [Fact]
    public void Unclosed_front_matter_is_rejected()
    {
        using var content = new TestContent();
        Directory.CreateDirectory(Path.Combine(content.Posts, "p"));
        File.WriteAllText(Path.Combine(content.Posts, "p", "index.md"), "---\ntitle: T\nslug: s\n");
        Assert.Contains("not closed", content.Generate().Single(Codes.FrontMatter).Message);
    }

    [Fact]
    public void Windows_line_endings_and_bom_are_fine()
    {
        using var content = new TestContent();
        Directory.CreateDirectory(Path.Combine(content.Posts, "p"));
        File.WriteAllText(Path.Combine(content.Posts, "p", "index.md"),
            "\uFEFF---\r\ntitle: T\r\nslug: s\r\ndate: 2026-12-17\r\nsummary: S\r\n---\r\n\r\nBody\r\n");
        content.Generate().AssertNoErrors();
    }

    [Fact]
    public void Template_placeholder_cannot_be_published()
    {
        var error = One("title: T\nslug: s\ndate: 2026-12-17\nsummary: \"TODO: one or two sentences\"").Single(Codes.Placeholder);
        Assert.Equal(5, error.Line);

        using var content = new TestContent();
        content.Post("p", "title: T\nslug: s\ndate: 2026-12-17\nsummary: \"TODO: later\"\ndraft: true");
        content.Generate(drafts: true).AssertNoErrors();
    }
}
