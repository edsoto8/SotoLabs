using System.Text.Json;
using System.Text.Json.Serialization;
using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class RecentFilesListTests
{
    private static RecentFile File(string id, string? name = null) => new() { Id = id, Name = name ?? id + ".txt" };

    [Fact]
    public void Load_filters_invalid_entries_dedupes_and_caps()
    {
        var list = new RecentFilesList();
        var items = new List<RecentFile> { File("a"), File(""), File("b", ""), File("a", "dup.txt") };
        items.AddRange(Enumerable.Range(0, 20).Select(i => File($"x{i}")));
        list.Load(items);

        Assert.Equal(RecentFilesList.MaxEntries, list.Entries.Count);
        Assert.Equal("a", list.Entries[0].Id);
        Assert.Equal("a.txt", list.Entries[0].Name);
        Assert.Equal("x0", list.Entries[1].Id);
        Assert.Equal(list.Entries.Count, list.Entries.Select(e => e.Id).Distinct().Count());
    }

    [Fact]
    public void Load_null_clears()
    {
        var list = new RecentFilesList();
        list.Touch(File("a"));
        list.Load(null);
        Assert.Empty(list.Entries);
    }

    [Fact]
    public void Touch_moves_to_top_and_evicts_oldest()
    {
        var list = new RecentFilesList();
        for (var i = 0; i < RecentFilesList.MaxEntries; i++) Assert.Empty(list.Touch(File($"f{i}")));

        Assert.Empty(list.Touch(File("f3")));
        Assert.Equal("f3", list.Entries[0].Id);
        Assert.Equal(RecentFilesList.MaxEntries, list.Entries.Count);

        Assert.Equal(["f0"], list.Touch(File("new")));
        Assert.Equal("new", list.Entries[0].Id);
        Assert.Equal(RecentFilesList.MaxEntries, list.Entries.Count);
    }

    [Fact]
    public void Remove_and_Clear()
    {
        var list = new RecentFilesList();
        list.Touch(File("a"));
        list.Touch(File("b"));
        Assert.True(list.Remove("a"));
        Assert.False(list.Remove("a"));
        Assert.Equal(["b"], list.Entries.Select(e => e.Id));
        list.Clear();
        Assert.Empty(list.Entries);
    }

    [Fact]
    public void Load_tolerates_null_elements_from_corrupt_storage()
    {
        // SessionService.LoadRecentAsync only catches JsonException, so this crashes start-up.
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var items = JsonSerializer.Deserialize<List<RecentFile>>("[null, {\"id\":\"a\",\"name\":\"a.txt\"}]", options);
        var list = new RecentFilesList();
        list.Load(items);
        Assert.Equal(["a"], list.Entries.Select(e => e.Id));
    }
}
