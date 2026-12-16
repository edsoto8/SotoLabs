using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class HistoryServiceTests
{
    private readonly InMemoryKeyValueStore store = new();
    private readonly HistoryService history;
    private long now = BaseTime;

    public HistoryServiceTests()
    {
        history = new HistoryService(store) { SaveDelayMs = 0, Clock = () => now++ };
    }

    private static string[] Paths(IEnumerable<HistoryItem> items) => items.Select(i => i.Path).ToArray();

    [Fact]
    public void Recent_is_newest_first_and_frequent_needs_repeat_visits()
    {
        history.VisitFolder("dev", "a");
        history.VisitFolder("dev", "b");
        history.VisitFolder("dev", "c");
        history.VisitFolder("dev", "a");
        history.VisitFolder("dev", "b");
        history.VisitFolder("dev", "b");
        Assert.Equal(["b", "a", "c"], Paths(history.RecentFolders));
        Assert.Equal(["b", "a"], Paths(history.FrequentFolders));
        Assert.Equal(3, history.RecentFolders[0].Count);
        Assert.True(history.RecentFolders[0].IsDirectory);
    }

    [Fact]
    public void Folders_and_files_are_separate_and_keyed_by_root_and_path()
    {
        history.VisitFolder("dev", "x");
        history.VisitFolder("docs", "x");
        history.PreviewFile("dev", "x/readme.md");
        Assert.Equal(2, history.RecentFolders.Count);
        var file = Assert.Single(history.RecentFiles);
        Assert.False(file.IsDirectory);
        Assert.Equal("x/readme.md", file.Path);
    }

    [Fact]
    public void Nothing_is_recorded_while_disabled_or_without_a_location()
    {
        history.Enabled = false;
        history.VisitFolder("dev", "a");
        history.PreviewFile("dev", "a.txt");
        history.RecordSearch("q", SearchScope.Subtree, false);
        history.RecordCommand("nav.back");
        history.Enabled = true;
        history.VisitFolder("", "a");
        history.RecordSearch("   ", SearchScope.Subtree, false);
        Assert.Empty(history.RecentFolders);
        Assert.Empty(history.RecentFiles);
        Assert.Empty(history.RecentSearches);
        Assert.Equal(0, history.CommandUses("nav.back"));
        Assert.False(store.Documents.ContainsKey(HistoryService.Key));
    }

    [Fact]
    public void Searches_are_deduplicated_and_bounded()
    {
        history.RecordSearch("invoice", SearchScope.Subtree, false);
        history.RecordSearch("other", SearchScope.Subtree, false);
        history.RecordSearch("invoice", SearchScope.Subtree, false);
        history.RecordSearch("invoice", SearchScope.AllLocations, false);
        history.RecordSearch("invoice", SearchScope.AllLocations, true);
        Assert.Equal(4, history.RecentSearches.Count);
        Assert.Equal("invoice", history.RecentSearches[0].Query);
        Assert.True(history.RecentSearches[0].Content);

        for (var i = 0; i < HistoryService.MaxSearches + 5; i++) history.RecordSearch("q" + i, SearchScope.Subtree, false);
        Assert.Equal(HistoryService.MaxSearches, history.RecentSearches.Count);
        Assert.Equal("q" + (HistoryService.MaxSearches + 4), history.RecentSearches[0].Query);
    }

    [Fact]
    public void Commands_are_counted_with_last_use()
    {
        history.RecordCommand("palette");
        history.RecordCommand("palette");
        Assert.Equal(2, history.CommandUses("palette"));
        Assert.Equal(now - 1, history.CommandLastUsed("palette"));
        Assert.Equal(0, history.CommandUses("other"));
        Assert.Equal(0, history.CommandLastUsed("other"));
    }

    [Fact]
    public void Changed_is_raised_for_visits_but_not_for_command_counts()
    {
        var changed = 0;
        history.Changed += () => changed++;
        history.VisitFolder("dev", "a");
        history.RecordCommand("x");
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Oldest_rarely_used_folder_is_evicted_first()
    {
        history.VisitFolder("dev", "often");
        history.VisitFolder("dev", "often");
        history.VisitFolder("dev", "often");
        for (var i = 0; i < HistoryService.MaxFolders - 1; i++) history.VisitFolder("dev", "once" + i);
        Assert.Equal(HistoryService.MaxFolders, history.RecentFolders.Count);
        history.VisitFolder("dev", "newest");
        Assert.Equal(HistoryService.MaxFolders, history.RecentFolders.Count);
        var paths = Paths(history.RecentFolders);
        Assert.Contains("often", paths);
        Assert.Contains("newest", paths);
        Assert.DoesNotContain("once0", paths);
    }

    [Fact]
    public void The_folder_just_visited_is_never_the_one_evicted()
    {
        // Every remembered folder is frequently used, so the new one (visited once) is the "least valuable";
        // it must still be kept, because it is the most recent visit.
        for (var i = 0; i < HistoryService.MaxFolders; i++)
        {
            for (var n = 0; n < 3; n++) history.VisitFolder("dev", "f" + i);
        }

        history.VisitFolder("dev", "brand-new");
        var paths = Paths(history.RecentFolders);
        Assert.Equal(HistoryService.MaxFolders, paths.Length);
        Assert.Equal("brand-new", paths[0]);
        Assert.DoesNotContain("f0", paths);
    }

    [Fact]
    public void Files_are_bounded_too()
    {
        for (var i = 0; i < HistoryService.MaxFiles + 3; i++) history.PreviewFile("dev", $"file{i}.txt");
        Assert.Equal(HistoryService.MaxFiles, history.RecentFiles.Count);
        Assert.Equal($"file{HistoryService.MaxFiles + 2}.txt", history.RecentFiles[0].Path);
    }

    [Fact]
    public void RemoveRoot_forgets_folders_and_files_of_that_location()
    {
        history.VisitFolder("gone", "a");
        history.PreviewFile("gone", "a/b.txt");
        history.VisitFolder("kept", "a");
        history.RemoveRoot("gone");
        Assert.Equal(["kept"], history.RecentFolders.Select(f => f.RootId));
        Assert.Empty(history.RecentFiles);
    }

    [Fact]
    public async Task History_is_persisted_and_reloaded()
    {
        history.VisitFolder("dev", "a");
        history.PreviewFile("dev", "a/x.txt");
        history.RecordSearch("q", SearchScope.CurrentFolder, true);
        history.RecordCommand("palette");
        await history.FlushAsync();
        Assert.True(store.Documents.ContainsKey(HistoryService.Key));

        var reloaded = new HistoryService(store);
        await reloaded.LoadAsync();
        Assert.Equal(["a"], Paths(reloaded.RecentFolders));
        Assert.Equal(["a/x.txt"], Paths(reloaded.RecentFiles));
        Assert.Equal(SearchScope.CurrentFolder, reloaded.RecentSearches.Single().Scope);
        Assert.Equal(1, reloaded.CommandUses("palette"));
    }

    [Fact]
    public async Task Delayed_saves_are_written_by_Flush()
    {
        var delayed = new HistoryService(store) { SaveDelayMs = 3_600_000, Clock = () => now };
        delayed.VisitFolder("dev", "a");
        Assert.False(store.Documents.ContainsKey(HistoryService.Key));
        await delayed.FlushAsync();
        Assert.Contains("\"a\"", store.Documents[HistoryService.Key]);
        // Clearing cancels the pending timer and removes the stored document.
        await delayed.ClearAsync();
        Assert.False(store.Documents.ContainsKey(HistoryService.Key));
    }

    [Fact]
    public async Task Clear_forgets_everything_and_notifies()
    {
        history.VisitFolder("dev", "a");
        history.RecordCommand("x");
        var changed = 0;
        history.Changed += () => changed++;
        await history.ClearAsync();
        Assert.Empty(history.RecentFolders);
        Assert.Equal(0, history.CommandUses("x"));
        Assert.False(store.Documents.ContainsKey(HistoryService.Key));
        Assert.Equal(1, changed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{broken")]
    [InlineData("[1,2]")]
    public async Task Corrupt_history_loads_as_empty(string? json)
    {
        if (json is not null) store.Documents[HistoryService.Key] = json;
        await history.LoadAsync();
        Assert.Empty(history.RecentFolders);
        Assert.Empty(history.RecentSearches);
    }
}
