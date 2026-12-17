using System.Reflection;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class BookmarkServiceTests
{
    private readonly InMemoryKeyValueStore store = new();
    private readonly BookmarkService service;
    private long now = BaseTime;

    public BookmarkServiceTests()
    {
        service = new BookmarkService(store) { Clock = () => now };
    }

    private Task<Bookmark> Add(string name, string path, string root = "dev", string? category = null, bool pinned = false,
        BookmarkType type = BookmarkType.Folder) =>
        service.AddAsync(new Bookmark { Name = name, RootId = root, Path = path, Category = category, Pinned = pinned, Type = type });

    private string[] Names(IEnumerable<Bookmark> items) => items.Select(b => b.Name).ToArray();

    [Fact]
    public async Task Add_assigns_order_and_creation_time_and_persists()
    {
        var changed = 0;
        service.Changed += () => changed++;
        var a = await Add("A", "Projects");
        now += 1000;
        var b = await Add("B", "Projects/SotoLabs");
        Assert.Equal(0, a.Order);
        Assert.Equal(1, b.Order);
        Assert.Equal(BaseTime, a.CreatedAt);
        Assert.Equal(BaseTime + 1000, b.CreatedAt);
        Assert.Equal(2, changed);
        Assert.False(service.LastSaveFailed);
        Assert.Contains("Projects/SotoLabs", store.Documents[BookmarkService.Key]);

        var reloaded = new BookmarkService(store);
        await reloaded.LoadAsync();
        Assert.Equal(["A", "B"], Names(reloaded.All));
        Assert.Equal(a.Id, reloaded.Find(a.Id)!.Id);
    }

    [Fact]
    public async Task Adding_the_same_location_twice_returns_the_existing_bookmark()
    {
        var a = await Add("A", "Projects");
        var again = await Add("Other name", "Projects");
        Assert.Same(a, again);
        Assert.Single(service.All);
        // A file and a folder bookmark for the same path are different things; searches never dedupe.
        await Add("as file", "Projects", type: BookmarkType.File);
        await service.AddAsync(new Bookmark { Name = "s1", Type = BookmarkType.Search, Query = "ext:pdf" });
        await service.AddAsync(new Bookmark { Name = "s2", Type = BookmarkType.Search, Query = "ext:pdf" });
        Assert.Equal(4, service.All.Count);
        Assert.Equal(a, service.FindLocation("dev", "Projects", BookmarkType.Folder));
        Assert.Null(service.FindLocation("dev", "projects"));
    }

    [Fact]
    public async Task Rename_through_Update_keeps_identity_and_location()
    {
        var a = await Add("Old", "Projects");
        var copy = a.Clone();
        copy.Name = "New name";
        copy.Category = "Work";
        await service.UpdateAsync(copy);
        var stored = service.Find(a.Id)!;
        Assert.Equal("New name", stored.Name);
        Assert.Equal("Work", stored.Category);
        Assert.Equal("Projects", stored.Path);
        Assert.Contains("New name", store.Documents[BookmarkService.Key]);

        // Updating an unknown id is ignored.
        await service.UpdateAsync(new Bookmark { Id = "nope", Name = "x" });
        Assert.Single(service.All);
    }

    [Fact]
    public async Task Move_reorders_within_the_same_category_only()
    {
        var a = await Add("A", "a", category: "Work");
        var x = await Add("X", "x", category: "Home");
        var b = await Add("B", "b", category: "work");
        var c = await Add("C", "c", category: "Work");

        await service.MoveAsync(c.Id, -1);
        Assert.Equal(["A", "C", "B"], Names(service.All.Where(z => z.Category!.Equals("work", StringComparison.OrdinalIgnoreCase)).OrderBy(z => z.Order)));
        await service.MoveAsync(c.Id, -1);
        await service.MoveAsync(c.Id, -1); // already first: no-op
        Assert.Equal(["C", "A", "B"], Names(service.All.Where(z => z.Category != "Home").OrderBy(z => z.Order)));
        // Orders stay dense after every change.
        Assert.Equal([0, 1, 2, 3], service.All.Select(z => z.Order).Order());
        Assert.Equal("X", x.Name);
        await service.MoveAsync("missing", 1);
    }

    [Fact]
    public async Task Pinned_bookmarks_are_ordered_and_limited_to_nine()
    {
        for (var i = 0; i < BookmarkService.MaxPinned; i++) await Add("P" + i, "p" + i, pinned: true);
        var tenth = await Add("P9", "p9", pinned: true);
        Assert.False(tenth.Pinned);
        Assert.Equal(BookmarkService.MaxPinned, service.Pinned.Count);
        Assert.False(await service.SetPinnedAsync(tenth.Id, true));
        Assert.False(await service.SetPinnedAsync("missing", true));

        Assert.True(await service.SetPinnedAsync(service.Pinned[0].Id, false));
        Assert.True(await service.SetPinnedAsync(tenth.Id, true));
        Assert.Equal("P9", service.Pinned[^1].Name);
        Assert.Equal(BookmarkService.MaxPinned, service.Pinned.Count);

        await service.MoveAsync(tenth.Id, -1);
        Assert.Equal("P9", service.Pinned[^2].Name);
    }

    [Fact]
    public async Task Removing_a_bookmark_removes_only_the_bookmark_never_the_file()
    {
        var fs = Workspace();
        var before = (await fs.ListAsync("dev", "Projects/SotoLabs")).Entries.Select(e => e.Name).Order().ToList();
        var bookmark = await Add("SotoLabs", "Projects/SotoLabs");
        var readme = await Add("Readme", "Projects/SotoLabs/README.md", type: BookmarkType.File);

        await service.RemoveAsync(bookmark.Id);
        await service.RemoveAsync(readme.Id);
        await service.RemoveAsync("not-there");
        Assert.Empty(service.All);

        var after = (await fs.ListAsync("dev", "Projects/SotoLabs")).Entries.Select(e => e.Name).Order().ToList();
        Assert.Equal(before, after);
        Assert.Equal("# SotoLabs", (await fs.ReadTextAsync("dev", "Projects/SotoLabs/README.md", 1000)).Text);
        Assert.Equal("[]", store.Documents[BookmarkService.Key]);
    }

    [Fact]
    public void Bookmark_service_has_no_access_to_any_file_system()
    {
        var parameters = typeof(BookmarkService).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType);
        Assert.Equal([typeof(IKeyValueStore)], parameters);
        var fields = typeof(BookmarkService).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.DoesNotContain(fields, f => typeof(IReadOnlyFileSystem).IsAssignableFrom(f.FieldType));
    }

    [Fact]
    public async Task MarkAccessed_counts_uses_without_notifying()
    {
        var a = await Add("A", "a");
        var changed = 0;
        service.Changed += () => changed++;
        now = BaseTime + 5000;
        await service.MarkAccessedAsync(a.Id);
        await service.MarkAccessedAsync(a.Id);
        await service.MarkAccessedAsync("missing");
        Assert.Equal(2, a.AccessCount);
        Assert.Equal(BaseTime + 5000, a.LastAccessedAt);
        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task Retarget_moves_bookmarks_to_a_repaired_location()
    {
        await Add("A", "a", root: "old");
        await Add("B", "b", root: "other");
        await service.RetargetRootAsync("old", "new");
        Assert.Equal(["new", "other"], service.All.Select(b => b.RootId));
    }

    [Fact]
    public async Task Search_matches_name_category_and_path()
    {
        await Add("Invoices", "Finance/2024", category: "Work");
        await Add("Holiday photos", "Pictures/Beach");
        await Add("Scripts", "dev/scripts", category: "Work");
        Assert.Equal(["Invoices", "Holiday photos", "Scripts"], Names(service.Search("  ")));
        Assert.Equal("Invoices", service.Search("invoices")[0].Name);
        Assert.Equal(["Invoices", "Scripts"], Names(service.Search("work")).Order());
        Assert.Equal("Holiday photos", Assert.Single(service.Search("beach")).Name);
        Assert.Empty(service.Search("zzzzqqq"));
    }

    [Fact]
    public async Task Categories_lists_each_group_once()
    {
        await Add("A", "a", category: "Work");
        await Add("B", "b");
        await Add("C", "c", category: "Work");
        Assert.Equal(["Work", ""], service.Categories);
    }

    [Fact]
    public async Task Load_drops_invalid_records_and_clamps_paths_into_the_root()
    {
        store.Documents[BookmarkService.Key] = """
            [
              null,
              { "id": "", "name": "no id", "rootId": "dev" },
              { "id": "noroot", "name": "no root", "rootId": "" },
              { "id": "ok", "name": "ok", "rootId": "dev", "path": "a\\b//c/./d" },
              { "id": "escape", "name": "escape", "rootId": "dev", "path": "../../etc/passwd" },
              { "id": "search", "name": "search", "type": "Search", "query": "ext:pdf", "path": "../not-normalized" },
              { "id": "z", "name": "z", "rootId": "dev", "order": 50 }
            ]
            """;
        await service.LoadAsync();
        Assert.Equal(["ok", "escape", "search", "z"], service.All.Select(b => b.Id));
        Assert.Equal("a/b/c/d", service.Find("ok")!.Path);
        Assert.Equal("", service.Find("escape")!.Path);
        Assert.Equal("../not-normalized", service.Find("search")!.Path);
        Assert.Equal([0, 1, 2, 3], service.All.Select(b => b.Order).Order());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{oops")]
    [InlineData("{}")]
    public async Task Load_of_missing_or_corrupt_data_starts_empty(string? json)
    {
        if (json is not null) store.Documents[BookmarkService.Key] = json;
        await service.LoadAsync();
        Assert.Empty(service.All);
    }

    [Fact]
    public async Task A_failing_store_is_reported()
    {
        store.FailWrites = true;
        await Add("A", "a");
        Assert.True(service.LastSaveFailed);
        Assert.Single(service.All);
    }

    [Fact]
    public async Task Clear_removes_every_bookmark_and_the_document()
    {
        await Add("A", "a");
        await service.ClearAsync();
        Assert.Empty(service.All);
        Assert.False(store.Documents.ContainsKey(BookmarkService.Key));
    }

    [Fact]
    public async Task Malicious_names_round_trip_as_plain_text()
    {
        for (var i = 0; i < MaliciousNames.Length; i++) await Add(MaliciousNames[i], "p/" + i);
        var reloaded = new BookmarkService(store);
        await reloaded.LoadAsync();
        Assert.Equal(MaliciousNames, reloaded.All.Select(b => b.Name));
    }
}
