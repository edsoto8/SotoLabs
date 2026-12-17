using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Pages;
using SotoLabs.Projects.Services;

namespace SotoLabs.Projects.ComponentTests;

public sealed class SettingsPageTests : ProjectsTestContext
{
    [Fact]
    public void Renders_with_loose_js_and_shows_content_counts()
    {
        var (_, board) = CreateBoard();
        Cards.Create(List(board, "To Do").Id, "A card");

        var cut = Render<SettingsPage>();

        Assert.Equal("Settings & data", cut.Find("h1").TextContent);
        var content = cut.FindAll("dt").Single(d => d.TextContent == "Content").NextElementSibling!;
        Assert.Equal("1 workspace · 1 board · 5 lists · 1 card · 0 custom templates", content.TextContent);
        Assert.Contains("Not granted", cut.Markup);
    }

    [Fact]
    public void Shows_persistent_storage_as_granted_when_the_browser_reports_it()
    {
        Module.Setup<StorageInfo>("storageInfo").SetResult(new StorageInfo { Supported = true, Persisted = true, Usage = 2 * 1048576, Quota = 1073741824 });

        var cut = Render<SettingsPage>();

        Assert.Contains("Granted: the browser will not clear this data automatically.", cut.Markup);
        Assert.Equal("2 MB of about 1 GB available", cut.FindAll("dt").Single(d => d.TextContent == "Used by this site").NextElementSibling!.TextContent);
    }

    [Fact]
    public void Choosing_a_theme_saves_the_preference_and_applies_it()
    {
        var cut = Render<SettingsPage>();

        cut.FindAll("label.pm-check").Single(l => l.TextContent.Trim() == nameof(ThemeMode.Dark)).QuerySelector("input")!.Change(true);

        Assert.Equal(ThemeMode.Dark, Ui.Preferences.Theme);
        Assert.Equal("dark", Module.VerifyInvoke("setThemeAttribute").Arguments.Single());
        Assert.Equal("sotolabs.projects.preferences", Module.VerifyInvoke("setItem").Arguments[0]);
    }

    [Fact]
    public void Attachment_size_limit_is_clamped_to_50_MB()
    {
        var cut = Render<SettingsPage>();

        cut.Find("input#pm-set-max").Change("500");

        Assert.Equal(50L * 1024 * 1024, Store.Settings.MaxAttachmentBytes);
    }
}
