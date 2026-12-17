using Bunit;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class WelcomeTests : ExplorerComponentTestContext
{
    private readonly List<string> events = [];

    private IRenderedComponent<Welcome> RenderWelcome(BrowserCapabilities capabilities) =>
        Render<Welcome>(p => p
            .Add(x => x.Capabilities, capabilities)
            .Add(x => x.AddShortcut, "Ctrl+O")
            .Add(x => x.PaletteShortcut, "Ctrl+K")
            .Add(x => x.HelpShortcut, "F1")
            .Add(x => x.OnAdd, () => events.Add("add"))
            .Add(x => x.OnSnapshot, () => events.Add("snapshot"))
            .Add(x => x.OnHelp, () => events.Add("help")));

    [Fact]
    public void Live_access_browsers_get_an_add_folder_button()
    {
        var cut = RenderWelcome(new BrowserCapabilities { DirectoryPicker = true });
        Assert.Equal("Welcome", cut.Find("[role=region]").GetAttribute("aria-label"));
        Assert.Contains("it never creates, changes, moves or deletes files", cut.Find(".sx-lead").TextContent);
        var add = cut.Find(".sx-btn-primary");
        Assert.Contains("Add a folder…", add.TextContent);
        Assert.Equal("Ctrl+O", add.QuerySelector("kbd")!.TextContent);
        add.Click();
        Assert.Equal(["add"], events);
        Assert.Equal(["Ctrl+K", "F1", "F6"], cut.FindAll(".sx-welcome-keys kbd").Select(k => k.TextContent));
    }

    [Fact]
    public void Other_browsers_are_offered_a_snapshot()
    {
        var cut = RenderWelcome(new BrowserCapabilities { DirectoryInput = true });
        Assert.Contains("This browser can't open folders live.", cut.Find(".sx-callout").TextContent);
        var snapshot = cut.Find(".sx-btn-primary");
        Assert.Contains("snapshot", snapshot.TextContent);
        Assert.False(snapshot.HasAttribute("disabled"));
        snapshot.Click();
        Assert.Equal(["snapshot"], events);
    }

    [Fact]
    public void Snapshot_is_disabled_without_folder_input_support()
    {
        var cut = RenderWelcome(new BrowserCapabilities());
        Assert.True(cut.Find(".sx-btn-primary").HasAttribute("disabled"));
    }

    [Fact]
    public void Learn_more_opens_help()
    {
        var cut = RenderWelcome(new BrowserCapabilities { DirectoryPicker = true });
        cut.FindAll("button").Single(b => b.TextContent == "Learn more").Click();
        Assert.Equal(["help"], events);
    }

    [Fact]
    public void Offers_no_file_changing_actions()
    {
        AssertNoFileWriteActions(RenderWelcome(new BrowserCapabilities { DirectoryPicker = true }));
        AssertNoFileWriteActions(RenderWelcome(new BrowserCapabilities { DirectoryInput = true }));
    }
}

public class AnalysisDialogTests : ExplorerComponentTestContext
{
    private readonly List<AnalysisDialog.RevealTarget> revealed = [];
    private int closed;
    private int cancelled;

    private static async Task<AnalysisRun> AnalyzeAsync(InMemoryFileSystem fs, IReadOnlyCollection<string>? exclusions = null)
    {
        var run = new DirectoryAnalysisService(fs).Start(Root, "", exclusions);
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        return run;
    }

    private IRenderedComponent<AnalysisDialog> RenderAnalysis(AnalysisRun run) =>
        Render<AnalysisDialog>(p => p
            .Add(x => x.Run, run)
            .Add(x => x.RootName, "Projects")
            .Add(x => x.OnClose, () => closed++)
            .Add(x => x.OnCancel, () => cancelled++)
            .Add(x => x.OnReveal, (AnalysisDialog.RevealTarget t) => revealed.Add(t)));

    private InMemoryFileSystem Tree()
    {
        Fs.AddFile(Root, "big/movie.mp4", "", 300, size: 5000)
            .AddFile(Root, "src/a/index.js", "", 100, size: 40)
            .AddFile(Root, "src/b/index.js", "", 400, size: 60)
            .AddFile(Root, "readme.md", "", 500, size: 7)
            .AddDirectory(Root, "empty")
            .AddFile(Root, "node_modules/pkg/lib.js", "", 1, size: 99999);
        return Fs;
    }

    private static AngleSharp.Dom.IElement Section(IRenderedComponent<AnalysisDialog> cut, string heading) =>
        cut.FindAll(".sx-analysis-grid section").Single(s => s.QuerySelector("h3")!.TextContent == heading);

    [Fact]
    public async Task Shows_totals_and_rankings()
    {
        var run = await AnalyzeAsync(Tree(), ["node_modules"]);
        var cut = RenderAnalysis(run);
        Assert.Equal("Analysis — Projects", cut.Find("h2").TextContent);
        var stats = cut.Find(".sx-stats").TextContent;
        Assert.Contains("4 files", stats);
        Assert.Contains(Format.Size(5107) + " total", stats);
        Assert.Equal("movie.mp4", Section(cut, "Largest files").QuerySelector("button")!.TextContent);
        Assert.Contains(".mp4", Section(cut, "File types").TextContent);
        Assert.Contains("empty", Section(cut, "Empty folders").TextContent);
    }

    [Fact]
    public async Task Same_name_groups_are_labelled_as_not_confirmed_duplicates()
    {
        var cut = RenderAnalysis(await AnalyzeAsync(Tree(), ["node_modules"]));
        var section = Section(cut, "Files with the same name");
        Assert.Contains("Same name only — contents were not compared, so these are not confirmed duplicates.", section.TextContent);
        Assert.Contains("index.js", section.QuerySelector("summary")!.TextContent);
        Assert.Contains("× 2", section.QuerySelector("summary")!.TextContent);
        Assert.DoesNotContain(cut.FindAll("h3"), h => h.TextContent.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Exclusions_and_partial_results_are_explained()
    {
        var run = await AnalyzeAsync(Tree(), ["node_modules"]);
        var cut = RenderAnalysis(run);
        Assert.Contains("1 excluded folders not counted (node_modules)", cut.Find(".sx-hint").TextContent);
        Assert.Contains("Totals therefore cover only what was read.", cut.Find(".sx-hint").TextContent);
        Assert.Equal(run.StatusText, cut.Find(".sx-analysis-head span").TextContent);
        Assert.NotEqual("Complete", run.StatusText);
        Assert.Contains("sx-warn-text", cut.Find(".sx-analysis-head span").ClassList);
    }

    [Fact]
    public void Running_analysis_can_be_stopped()
    {
        var run = new AnalysisRun { RootId = Root, Path = "src", Files = 3, Folders = 1 };
        var cut = RenderAnalysis(run);
        Assert.Equal("Analysis — src", cut.Find("h2").TextContent);
        Assert.Contains("Analyzing… 3 files, 1 folders", cut.Find(".sx-analysis-head").TextContent);
        cut.FindAll("button").Single(b => b.TextContent == "Stop").Click();
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public async Task Clicking_results_reveals_them()
    {
        var cut = RenderAnalysis(await AnalyzeAsync(Tree(), ["node_modules"]));
        Section(cut, "Largest files").QuerySelector("button")!.Click();
        Section(cut, "Largest folders").QuerySelector("button")!.Click();
        Assert.Equal(new AnalysisDialog.RevealTarget("big/movie.mp4", false), revealed[0]);
        Assert.Equal(new AnalysisDialog.RevealTarget("big", true), revealed[1]);
    }

    [Fact]
    public void Paths_render_as_text()
    {
        var run = new AnalysisRun { RootId = Root, Path = "", Status = SearchStatus.Complete };
        run.EmptyDirectories.Add("<img src=x onerror=alert(1)>");
        var cut = RenderAnalysis(run);
        Assert.Contains("<img src=x onerror=alert(1)>", Section(cut, "Empty folders").TextContent);
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public async Task Offers_no_file_changing_actions()
    {
        AssertNoFileWriteActions(RenderAnalysis(await AnalyzeAsync(Tree(), ["node_modules"])));
    }
}
