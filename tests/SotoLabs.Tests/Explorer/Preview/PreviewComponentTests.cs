using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Preview;

/// <summary>bUnit context with PreviewService over an in-memory file system.</summary>
public abstract class PreviewTestContext : BunitContext
{
    protected const string Root = "r1";
    protected readonly InMemoryFileSystem Fs = new();

    protected PreviewTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Fs.AddRoot(Root)
            .AddFile(Root, "src/Program.cs", "class Program {}\n")
            .AddFile(Root, "site/page.html", "<script>alert('x')</script><b>bold</b>")
            .AddFile(Root, "data/people.csv", "id,name\n1,Ada\n2,Grace\n3,Linus\n")
            .AddFile(Root, "img/photo.png", "", size: 2048)
            .AddFile(Root, "docs/manual.pdf", "")
            .AddFile(Root, "media/song.mp3", "")
            .AddFile(Root, "media/clip.webm", "")
            .AddFile(Root, "tools.zip", "", size: 10)
            .AddBinary(Root, "odd.log", [1, 0, 2]);
        Services.AddSingleton<IReadOnlyFileSystem>(Fs);
        Services.AddSingleton(new PreviewService(Fs));
    }

    protected static FileEntry Entry(string path, bool dir = false) => new(Root, EntryPath.Parent(path), EntryPath.Name(path), dir);
}

public class FilePreviewTests : PreviewTestContext
{
    private IRenderedComponent<FilePreview> RenderPreview(FileEntry? entry, Action<ComponentParameterCollectionBuilder<FilePreview>>? extra = null) =>
        Render<FilePreview>(p =>
        {
            p.Add(x => x.Entry, entry).Add(x => x.RootName, "Projects").Add(x => x.Settings, new ExplorerSettings());
            extra?.Invoke(p);
        });

    [Fact]
    public void Shows_header_with_name_type_and_location()
    {
        var cut = RenderPreview(Entry("src/Program.cs"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-text]")));
        Assert.Equal("Program.cs", cut.Find(".fp-name").TextContent);
        Assert.Contains("C# source", cut.Find(".fp-meta").TextContent);
        Assert.Equal("Projects/src", cut.Find(".fp-location").TextContent);
    }

    [Fact]
    public void Text_files_render_into_the_text_host_with_a_toolbar()
    {
        var cut = RenderPreview(Entry("src/Program.cs"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-text]")));
        var toolbar = cut.Find(".fp-toolbar").TextContent;
        Assert.Contains("Find", toolbar);
        Assert.Contains("Wrap", toolbar);
        Assert.Contains("Copy", toolbar);
        Assert.Contains("UTF-8", cut.Find(".fp-footer").TextContent);
    }

    [Fact]
    public void Html_is_never_rendered_as_markup()
    {
        var cut = RenderPreview(Entry("site/page.html"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-text]")));
        Assert.Empty(cut.FindAll("script"));
        Assert.Empty(cut.FindAll("iframe"));
        Assert.DoesNotContain("<b>bold</b>", cut.Markup);
    }

    [Fact]
    public void Csv_renders_a_table_with_row_numbers()
    {
        var cut = RenderPreview(Entry("data/people.csv"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-csv]")));
        var headers = cut.FindAll("thead th").Select(h => h.TextContent).ToList();
        Assert.Equal(["#", "id", "name"], headers);
        Assert.Equal(3, cut.FindAll("tbody tr").Count);
        Assert.Contains("3 rows shown", cut.Find(".fp-footer").TextContent);
    }

    [Fact]
    public void Image_uses_an_object_url()
    {
        var cut = RenderPreview(Entry("img/photo.png"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-image] img")));
        Assert.StartsWith("blob:", cut.Find("[data-preview-image] img").GetAttribute("src"));
        Assert.Contains("Fit", cut.Find(".fp-toolbar").TextContent);
    }

    [Fact]
    public async Task Image_zoom_steps_and_resets_to_fit()
    {
        var cut = RenderPreview(Entry("img/photo.png"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-image]")));
        await cut.InvokeAsync(() => cut.Instance.ZoomAsync(1));
        cut.WaitForAssertion(() => Assert.Contains("125%", cut.Find(".fp-toolbar").TextContent));
        await cut.InvokeAsync(() => cut.Instance.ZoomAsync(-1));
        await cut.InvokeAsync(() => cut.Instance.ZoomAsync(-1));
        cut.WaitForAssertion(() => Assert.Contains("90%", cut.Find(".fp-toolbar").TextContent));
        await cut.InvokeAsync(() => cut.Instance.ZoomAsync(0));
        cut.WaitForAssertion(() => Assert.Contains("fp-fit", cut.Find("[data-preview-image]").ClassName));
    }

    [Fact]
    public void Pdf_uses_an_unsandboxed_iframe()
    {
        var cut = RenderPreview(Entry("docs/manual.pdf"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("iframe.fp-pdf")));
        var frame = cut.Find("iframe.fp-pdf");
        Assert.StartsWith("blob:", frame.GetAttribute("src"));
        Assert.False(frame.HasAttribute("sandbox"));
    }

    [Fact]
    public void Pdf_falls_back_when_the_browser_has_no_viewer()
    {
        var cut = RenderPreview(Entry("docs/manual.pdf"), p => p.Add(x => x.PdfSupported, false)
            .Add(x => x.OnDownload, (FileEntry _) => { }));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-kind=pdf-unsupported]")));
        Assert.Empty(cut.FindAll("iframe"));
        Assert.Contains("Download", cut.Markup);
    }

    [Fact]
    public void Audio_and_video_have_controls_and_never_autoplay()
    {
        var audio = RenderPreview(Entry("media/song.mp3"));
        audio.WaitForAssertion(() => Assert.NotEmpty(audio.FindAll("audio")));
        var a = audio.Find("audio");
        Assert.True(a.HasAttribute("controls"));
        Assert.False(a.HasAttribute("autoplay"));
        Assert.Equal("metadata", a.GetAttribute("preload"));

        var video = RenderPreview(Entry("media/clip.webm"));
        video.WaitForAssertion(() => Assert.NotEmpty(video.FindAll("video")));
        Assert.False(video.Find("video").HasAttribute("autoplay"));
    }

    [Fact]
    public void Unsupported_files_explain_and_offer_download()
    {
        FileEntry? downloaded = null;
        var cut = RenderPreview(Entry("tools.zip"), p => p.Add(x => x.OnDownload, (FileEntry e) => downloaded = e));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-kind=none]")));
        Assert.Contains("Preview isn't available", cut.Markup);
        cut.Find("[data-preview-kind=none] button").Click();
        Assert.Equal("tools.zip", downloaded?.Name);
    }

    [Fact]
    public void Binary_text_file_is_shown_as_unsupported()
    {
        var cut = RenderPreview(Entry("odd.log"));
        cut.WaitForAssertion(() => Assert.Contains("binary data", cut.Markup));
        Assert.Empty(cut.FindAll("[data-preview-text]"));
    }

    [Fact]
    public void Missing_file_shows_an_error()
    {
        var cut = RenderPreview(Entry("gone.txt"));
        cut.WaitForAssertion(() => Assert.Contains("The file no longer exists.", cut.Find("[role=alert]").TextContent));
    }

    [Fact]
    public void Folder_shows_a_folder_message()
    {
        var cut = RenderPreview(Entry("src", dir: true));
        Assert.Contains("Folder", cut.Find(".fp-message").TextContent);
        Assert.DoesNotContain("Loading", cut.Markup);
    }

    [Fact]
    public void Nothing_selected()
    {
        var cut = RenderPreview(null);
        Assert.Contains("Nothing selected", cut.Markup);
    }

    [Fact]
    public void Changing_entry_releases_previous_object_urls()
    {
        var cut = RenderPreview(Entry("img/photo.png"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("img")));
        var before = Fs.ReleasedOwners.Count;
        cut.Render(p => p.Add(x => x.Entry, Entry("src/Program.cs")));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-text]")));
        Assert.True(Fs.ReleasedOwners.Count > before);
    }

    [Fact]
    public async Task Disposing_releases_object_urls()
    {
        var cut = RenderPreview(Entry("img/photo.png"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("img")));
        var before = Fs.ReleasedOwners.Count;
        await cut.Instance.DisposeAsync();
        Assert.True(Fs.ReleasedOwners.Count > before);
    }

    [Fact]
    public async Task Open_find_shows_the_find_box_for_text()
    {
        var cut = RenderPreview(Entry("src/Program.cs"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-text]")));
        await cut.InvokeAsync(() => cut.Instance.OpenFindAsync());
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("input[data-preview-find]")));
    }

    [Fact]
    public async Task Open_find_is_ignored_for_images()
    {
        var cut = RenderPreview(Entry("img/photo.png"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("img")));
        await cut.InvokeAsync(() => cut.Instance.OpenFindAsync());
        Assert.Empty(cut.FindAll("input[data-preview-find]"));
    }

    [Fact]
    public void Notepad_and_properties_callbacks_fire()
    {
        FileEntry? notepad = null;
        FileEntry? props = null;
        var cut = RenderPreview(Entry("src/Program.cs"), p => p
            .Add(x => x.OnOpenInNotepad, (FileEntry e) => notepad = e)
            .Add(x => x.OnShowProperties, (FileEntry e) => props = e));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-text]")));
        cut.FindAll(".fp-toolbar button").Single(b => b.TextContent.Trim() == "Notepad").Click();
        cut.Find("button[aria-label=Properties]").Click();
        Assert.Equal("Program.cs", notepad?.Name);
        Assert.Equal("Program.cs", props?.Name);
    }
}

public class QuickLookDialogTests : PreviewTestContext
{
    private int closed;
    private int next;
    private int previous;

    private IRenderedComponent<QuickLookDialog> RenderDialog(int position = 3, int count = 42) => Render<QuickLookDialog>(p => p
        .Add(x => x.Entry, Entry("src/Program.cs"))
        .Add(x => x.RootName, "Projects")
        .Add(x => x.Position, position)
        .Add(x => x.Count, count)
        .Add(x => x.OnClose, () => closed++)
        .Add(x => x.OnNext, () => next++)
        .Add(x => x.OnPrevious, () => previous++));

    [Fact]
    public void Has_dialog_semantics_and_region()
    {
        var cut = RenderDialog();
        var dialog = cut.Find("[role=dialog]");
        Assert.Equal("true", dialog.GetAttribute("aria-modal"));
        Assert.Equal("Quick Look: Program.cs", dialog.GetAttribute("aria-label"));
        Assert.Equal("quicklook", dialog.GetAttribute("data-region"));
        Assert.Equal("-1", dialog.GetAttribute("tabindex"));
    }

    [Fact]
    public void Shows_position()
    {
        var cut = RenderDialog();
        Assert.Equal("3 of 42", cut.Find("[data-ql-position]").TextContent);
    }

    [Fact]
    public void Buttons_invoke_callbacks()
    {
        var cut = RenderDialog();
        cut.Find("button[aria-label='Next file']").Click();
        cut.Find("button[aria-label='Previous file']").Click();
        cut.Find("button[aria-label='Close Quick Look']").Click();
        Assert.Equal((1, 1, 1), (next, previous, closed));
    }

    [Fact]
    public void Backdrop_click_closes()
    {
        var cut = RenderDialog();
        cut.Find(".ql-backdrop").Click();
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Single_item_disables_navigation()
    {
        var cut = RenderDialog(position: 1, count: 1);
        Assert.True(cut.Find("button[aria-label='Next file']").HasAttribute("disabled"));
        Assert.True(cut.Find("button[aria-label='Previous file']").HasAttribute("disabled"));
    }

    [Fact]
    public void Hosts_a_large_preview()
    {
        var cut = RenderDialog();
        Assert.NotEmpty(cut.FindAll(".fp.fp-large"));
    }
}

public class PreviewPaneTests : PreviewTestContext
{
    [Fact]
    public void Empty_state()
    {
        var cut = Render<PreviewPane>(p => p.Add(x => x.Entry, null));
        Assert.Equal("preview", cut.Find("aside").GetAttribute("data-region"));
        Assert.Contains("Select a file to preview", cut.Find("[data-preview-empty]").TextContent);
    }

    [Fact]
    public void Multi_selection_summary_with_total_size()
    {
        var cut = Render<PreviewPane>(p => p
            .Add(x => x.Entry, Entry("src/Program.cs"))
            .Add(x => x.SelectionCount, 3)
            .Add(x => x.SelectionTotalBytes, 2048L));
        var summary = cut.Find("[data-preview-multi]").TextContent;
        Assert.Contains("3 items selected", summary);
        Assert.Contains("2 KB", summary);
        Assert.Empty(cut.FindAll(".fp"));
    }

    [Fact]
    public void Multi_selection_without_known_size()
    {
        var cut = Render<PreviewPane>(p => p.Add(x => x.SelectionCount, 2));
        Assert.DoesNotContain("in selected files", cut.Markup);
    }

    [Fact]
    public void Single_entry_hosts_a_preview()
    {
        var cut = Render<PreviewPane>(p => p.Add(x => x.Entry, Entry("src/Program.cs")).Add(x => x.SelectionCount, 1));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-preview-text]")));
        Assert.Empty(cut.FindAll(".fp-large"));
    }
}
