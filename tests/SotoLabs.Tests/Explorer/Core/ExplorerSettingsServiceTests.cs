using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Core;

public class ExplorerSettingsServiceTests
{
    private readonly InMemoryKeyValueStore store = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("null")]
    public void Missing_or_corrupt_settings_fall_back_to_defaults(string? json)
    {
        var s = ExplorerSettingsService.Parse(json);
        Assert.Equal(ExplorerTheme.System, s.Theme);
        Assert.Equal(13, s.FontSize);
        Assert.Equal(6, s.Columns.Count);
        Assert.True(s.HistoryEnabled);
        Assert.Equal(ExplorerSettings.DefaultExclusions, s.IndexExclusions);
    }

    [Fact]
    public void Out_of_range_numbers_are_clamped()
    {
        var s = ExplorerSettingsService.Parse("""
            { "fontSize": 100, "sidebarWidth": -5, "previewWidth": 99999, "previewMaxKb": 1, "previewFontSize": 1000,
              "contentSearchMaxFileKb": 0, "contentSearchMaxFiles": 999999999, "searchConcurrency": 64, "indexBatchSize": 1 }
            """);
        Assert.Equal(20, s.FontSize);
        Assert.Equal(160, s.SidebarWidth);
        Assert.Equal(1200, s.PreviewWidth);
        Assert.Equal(64, s.PreviewMaxKb);
        Assert.Equal(24, s.PreviewFontSize);
        Assert.Equal(16, s.ContentSearchMaxFileKb);
        Assert.Equal(100_000, s.ContentSearchMaxFiles);
        Assert.Equal(16, s.SearchConcurrency);
        Assert.Equal(100, s.IndexBatchSize);

        var low = ExplorerSettingsService.Parse("""{ "fontSize": 1, "searchConcurrency": 0 }""");
        Assert.Equal(10, low.FontSize);
        Assert.Equal(1, low.SearchConcurrency);
    }

    [Fact]
    public void Unknown_enum_values_are_reset()
    {
        var s = ExplorerSettingsService.Parse("""
            { "theme": 99, "density": 7, "defaultView": 42, "openBehavior": 5, "defaultSearchScope": 9 }
            """);
        Assert.Equal(ExplorerTheme.System, s.Theme);
        Assert.Equal(Density.Compact, s.Density);
        Assert.Equal(ViewMode.Details, s.DefaultView);
        Assert.Equal(OpenBehavior.DoubleClick, s.OpenBehavior);
        Assert.Equal(SearchScope.Subtree, s.DefaultSearchScope);
        // An unknown enum name makes the document unreadable: defaults rather than a crash.
        Assert.Equal(ExplorerTheme.System, ExplorerSettingsService.Parse("""{ "theme": "Neon" }""").Theme);
    }

    [Fact]
    public void Columns_are_deduplicated_completed_and_kept_sane()
    {
        var s = ExplorerSettingsService.Parse("""
            { "columns": [ { "column": "Size", "width": 5 }, { "column": "Size", "width": 300 }, { "column": "Name", "visible": false, "width": 99999 },
                           { "column": 77, "width": 100 } ] }
            """);
        Assert.Equal(6, s.Columns.Count);
        Assert.Equal(Enum.GetValues<ListColumn>().Order(), s.Columns.Select(c => c.Column).Order());
        Assert.Equal(ListColumn.Size, s.Columns[0].Column);
        Assert.Equal(48, s.Columns[0].Width);
        var name = s.Columns.Single(c => c.Column == ListColumn.Name);
        Assert.True(name.Visible);
        Assert.Equal(1200, name.Width);
    }

    [Fact]
    public void Index_exclusions_are_trimmed_and_deduplicated()
    {
        var s = ExplorerSettingsService.Parse("""{ "indexExclusions": [" .git ", ".GIT", "", "   ", "node_modules"] }""");
        Assert.Equal([".git", "node_modules"], s.IndexExclusions);
    }

    [Fact]
    public void Nulls_in_stored_settings_never_crash_loading()
    {
        var s = ExplorerSettingsService.Parse("""
            { "columns": [null, { "column": "Name" }], "indexExclusions": [null, "bin"], "shortcuts": { "a": null, "b": ["f2", null] } }
            """);
        Assert.Equal(6, s.Columns.Count);
        Assert.Equal(["bin"], s.IndexExclusions);
        Assert.False(s.Shortcuts.ContainsKey("a"));
        Assert.Equal(["f2"], s.Shortcuts["b"]);
        // And the result can be cloned and used.
        Assert.Equal(["f2"], s.Clone().Shortcuts["b"]);

        var nulls = ExplorerSettingsService.Parse("""{ "columns": null, "indexExclusions": null, "shortcuts": null }""");
        Assert.Equal(6, nulls.Columns.Count);
        Assert.Empty(nulls.IndexExclusions);
        Assert.Empty(nulls.Shortcuts);
    }

    [Fact]
    public async Task Update_persists_normalized_settings_and_Load_reads_them_back()
    {
        var service = new ExplorerSettingsService(store);
        var changed = 0;
        service.Changed += () => changed++;
        await service.UpdateAsync(s =>
        {
            s.Theme = ExplorerTheme.Dark;
            s.FontSize = 500;
            s.VimMode = true;
            s.Shortcuts["nav.back"] = ["alt+b"];
        });
        Assert.Equal(1, changed);
        Assert.True(service.CanPersist);
        Assert.Equal(20, service.Current.FontSize);
        var json = store.Preferences[ExplorerSettingsService.Key];
        Assert.Contains("\"Dark\"", json); // enums are stored by name

        var reloaded = new ExplorerSettingsService(store);
        await reloaded.LoadAsync();
        Assert.Equal(ExplorerTheme.Dark, reloaded.Current.Theme);
        Assert.Equal(20, reloaded.Current.FontSize);
        Assert.True(reloaded.Current.VimMode);
        Assert.Equal(["alt+b"], reloaded.Current.Shortcuts["nav.back"]);
    }

    [Fact]
    public async Task Update_works_on_a_copy_so_failed_changes_do_not_leak()
    {
        var service = new ExplorerSettingsService(store);
        var before = service.Current;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(s =>
        {
            s.FontSize = 18;
            s.Shortcuts["x"] = ["f1"];
            throw new InvalidOperationException("boom");
        }));
        Assert.Same(before, service.Current);
        Assert.Equal(13, service.Current.FontSize);
        Assert.Empty(service.Current.Shortcuts);
        Assert.Empty(store.Preferences);
    }

    [Fact]
    public async Task A_failing_store_is_reported_but_the_change_still_applies()
    {
        store.FailWrites = true;
        var service = new ExplorerSettingsService(store);
        await service.UpdateAsync(s => s.ShowPreview = true);
        Assert.False(service.CanPersist);
        Assert.True(service.Current.ShowPreview);
    }

    [Fact]
    public async Task Reset_restores_defaults_and_deletes_the_stored_document()
    {
        var service = new ExplorerSettingsService(store);
        await service.UpdateAsync(s => s.Theme = ExplorerTheme.Light);
        var changed = 0;
        service.Changed += () => changed++;
        await service.ResetAsync();
        Assert.Equal(ExplorerTheme.System, service.Current.Theme);
        Assert.False(store.Preferences.ContainsKey(ExplorerSettingsService.Key));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Clone_is_deep_for_collections()
    {
        var a = new ExplorerSettings();
        a.Shortcuts["x"] = ["f1"];
        var b = a.Clone();
        b.Shortcuts["x"].Add("f2");
        b.Shortcuts["y"] = [];
        b.Columns[0].Width = 999;
        b.IndexExclusions.Add("tmp");
        Assert.Equal(["f1"], a.Shortcuts["x"]);
        Assert.False(a.Shortcuts.ContainsKey("y"));
        Assert.NotEqual(999, a.Columns[0].Width);
        Assert.DoesNotContain("tmp", a.IndexExclusions);
    }
}
