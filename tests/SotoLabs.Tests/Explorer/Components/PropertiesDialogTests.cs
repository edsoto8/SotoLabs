using Bunit;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class PropertiesDialogTests : ExplorerComponentTestContext
{
    private const long Modified = 1710408360000;
    private int closed;
    private int copied;

    private IRenderedComponent<PropertiesDialog> RenderProps(FileEntry entry, MountedLocation? mount = null, DirectoryListing? listing = null,
        IndexStatus? index = null) =>
        Render<PropertiesDialog>(p => p
            .Add(x => x.Entry, entry)
            .Add(x => x.RootName, "Projects")
            .Add(x => x.Mount, mount)
            .Add(x => x.Listing, listing)
            .Add(x => x.IndexStatus, index)
            .Add(x => x.OnClose, () => closed++)
            .Add(x => x.OnCopyPath, () => copied++));

    private static Dictionary<string, string> Fields(IRenderedComponent<PropertiesDialog> cut) =>
        cut.FindAll(".sx-props dt").ToDictionary(dt => dt.TextContent, dt => dt.NextElementSibling!.TextContent.Trim());

    [Fact]
    public void File_shows_only_real_metadata()
    {
        var cut = RenderProps(File("docs/report.pdf", 2048, Modified));
        Assert.Equal("Properties — report.pdf", cut.Find("h2").TextContent);
        var f = Fields(cut);
        Assert.Equal(["Name", "Kind", "Extension", "Location", "Path", "Size", "Modified", "Preview"], f.Keys);
        Assert.Equal("report.pdf", f["Name"]);
        Assert.Equal("PDF document", f["Kind"]);
        Assert.Equal(".pdf", f["Extension"]);
        Assert.Equal("Projects/docs", f["Location"]);
        Assert.Equal("Projects/docs/report.pdf", f["Path"]);
        Assert.Equal("2.00 KB (2,048 bytes)", f["Size"]);
        Assert.Equal(Format.DateLong(Modified), f["Modified"]);
        Assert.Equal("PDF (browser viewer)", f["Preview"]);
    }

    [Fact]
    public void Never_shows_metadata_browsers_do_not_provide()
    {
        var cut = RenderProps(File("docs/report.pdf", 2048, Modified), Mount());
        var labels = Fields(cut).Keys.Select(k => k.ToLowerInvariant()).ToList();
        foreach (var invented in new[] { "created", "owner", "permissions", "attributes", "accessed", "author" })
        {
            Assert.DoesNotContain(labels, l => l.Contains(invented));
        }

        Assert.Contains("Created date, owner, permissions and attributes are not available to browsers, so they are not shown.", cut.Find(".sx-hint").TextContent);
    }

    [Fact]
    public void Unread_metadata_is_stated_honestly()
    {
        var f = Fields(RenderProps(File("docs/notes.txt")));
        Assert.Equal("Not read yet", f["Size"]);
        Assert.Equal("Unknown", f["Modified"]);
    }

    [Fact]
    public void Unreadable_metadata_is_stated_honestly()
    {
        var entry = File("docs/gone.txt");
        entry.MetadataError = true;
        var f = Fields(RenderProps(entry));
        Assert.Equal("Unavailable (the file could not be read)", f["Size"]);
        Assert.Equal("Unknown", f["Modified"]);
    }

    [Fact]
    public void Files_without_extension_have_no_extension_row()
    {
        var f = Fields(RenderProps(File("Makefile", 10, Modified)));
        Assert.DoesNotContain("Extension", f.Keys);
        Assert.Equal("Projects", f["Location"]);
    }

    [Theory]
    [InlineData("page.html", "Text (shown as plain text, never executed)")]
    [InlineData("clip.mp4", "Video (no autoplay)")]
    [InlineData("tools.zip", "Not previewable — metadata only")]
    public void Preview_row_describes_safe_handling(string name, string expected)
    {
        Assert.Equal(expected, Fields(RenderProps(File(name, 1, Modified)))["Preview"]);
    }

    [Fact]
    public void Folder_counts_only_this_level_and_says_when_sizes_are_still_loading()
    {
        var listing = new DirectoryListing
        {
            RootId = Root, Path = "docs", Ok = true, MetadataComplete = false,
            Entries = [File("docs/a.txt", 1024), File("docs/b.txt"), Folder("docs/sub")],
        };
        var f = Fields(RenderProps(Folder("docs"), Mount(), listing));
        Assert.DoesNotContain("Size", f.Keys);
        Assert.DoesNotContain("Modified", f.Keys);
        Assert.Equal("1 folders, 2 files (this level only)", f["Contains"]);
        Assert.Equal("1.00 KB (still reading)", f["Size of files here"]);
        Assert.Equal("Connected (read-only) · read-only", f["Access"]);
    }

    [Fact]
    public void Folder_without_a_listing_shows_no_counts()
    {
        var f = Fields(RenderProps(Folder("docs")));
        Assert.DoesNotContain("Contains", f.Keys);
        Assert.DoesNotContain("Size of files here", f.Keys);
    }

    [Fact]
    public void Location_entry_shows_access_and_index_state()
    {
        var location = new FileEntry(Root, NavigationService.LocationsParent, "Projects", true);
        var f = Fields(RenderProps(location, Mount(), index: new IndexStatus(IndexState.NotIndexed, null, 0, false, 0)));
        Assert.Equal("Location (mounted folder)", f["Kind"]);
        Assert.Equal("Projects", f["Location"]);
        Assert.DoesNotContain("Path", f.Keys);
        Assert.Equal("Not indexed", f["Search index"]);

        var indexed = Fields(RenderProps(location, Mount(), index: new IndexStatus(IndexState.Ready, 1, 12345, true, 0)));
        Assert.Equal("12,345 entries", indexed["Search index"]);
    }

    [Fact]
    public void Snapshot_access_is_described_as_not_live()
    {
        var f = Fields(RenderProps(Folder("docs"), Mount(kind: MountKind.Snapshot)));
        Assert.Equal("Snapshot (selected files) · snapshot (not live)", f["Access"]);
    }

    [Fact]
    public void Names_render_as_text()
    {
        var entry = new FileEntry(Root, "docs", "<img src=x onerror=alert(1)>.txt", false);
        var cut = RenderProps(entry);
        Assert.Equal("<img src=x onerror=alert(1)>.txt", Fields(cut)["Name"]);
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public void Buttons_copy_the_path_or_close()
    {
        var cut = RenderProps(File("docs/a.txt", 1, Modified));
        Assert.Equal(["Copy path", "Close"], cut.FindAll(".sx-form-actions button").Select(b => b.TextContent));
        cut.FindAll(".sx-form-actions button")[0].Click();
        cut.FindAll(".sx-form-actions button")[1].Click();
        Assert.Equal((1, 1), (copied, closed));
    }

    [Fact]
    public void Offers_no_rename_or_other_file_changing_action()
    {
        AssertNoFileWriteActions(RenderProps(File("docs/a.txt", 1, Modified), Mount()));
        AssertNoFileWriteActions(RenderProps(Folder("docs"), Mount()));
    }
}
