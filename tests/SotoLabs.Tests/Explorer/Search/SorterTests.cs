using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Search;

public class SorterTests
{
    [Fact]
    public void Natural_order_compares_digit_runs_by_value()
    {
        var names = new List<string> { "file10.txt", "file2.txt", "File1.txt", "file02.txt", "file1a.txt", "a", "B" };
        names.Sort(NaturalComparer.Instance);
        Assert.Equal(["a", "B", "File1.txt", "file1a.txt", "file2.txt", "file02.txt", "file10.txt"], names);
    }

    [Fact]
    public void Natural_order_handles_huge_numbers_and_nulls()
    {
        var c = NaturalComparer.Instance;
        Assert.True(c.Compare("v99999999999999999999999", "v100000000000000000000000") < 0);
        Assert.True(c.Compare(null, "a") < 0);
        Assert.Equal(0, c.Compare("same", "same"));
        Assert.NotEqual(0, c.Compare("Same", "same")); // total order
    }

    private static FileEntry F(string name, long? size = null, long? modified = null) =>
        new("r", "", name, false) { Size = size, ModifiedMs = modified };

    private static FileEntry D(string name) => new("r", "", name, true);

    [Fact]
    public void Folders_first_then_name()
    {
        var list = new List<FileEntry> { F("b.txt"), D("z"), F("a10.txt"), F("a9.txt"), D("a") };
        EntrySorter.Sort(list, new SortSpec(SortColumn.Name, false));
        Assert.Equal(["a", "z", "a9.txt", "a10.txt", "b.txt"], list.Select(e => e.Name));
    }

    [Fact]
    public void Descending_reverses_within_groups_but_keeps_folders_first()
    {
        var list = new List<FileEntry> { F("a.txt"), D("d1"), F("b.txt"), D("d2") };
        EntrySorter.Sort(list, new SortSpec(SortColumn.Name, true));
        Assert.Equal(["d2", "d1", "b.txt", "a.txt"], list.Select(e => e.Name));
    }

    [Fact]
    public void Folders_mixed_when_disabled()
    {
        var list = new List<FileEntry> { F("b.txt"), D("c"), F("a.txt") };
        EntrySorter.Sort(list, new SortSpec(SortColumn.Name, false, FoldersFirst: false));
        Assert.Equal(["a.txt", "b.txt", "c"], list.Select(e => e.Name));
    }

    [Fact]
    public void Size_sort_puts_unknown_sizes_lowest_and_breaks_ties_by_name()
    {
        var list = new List<FileEntry> { F("big", 500), F("unknown"), F("small-b", 10), F("small-a", 10) };
        EntrySorter.Sort(list, new SortSpec(SortColumn.Size, true));
        Assert.Equal(["big", "small-b", "small-a", "unknown"], list.Select(e => e.Name));
        EntrySorter.Sort(list, new SortSpec(SortColumn.Size, false));
        Assert.Equal(["unknown", "small-a", "small-b", "big"], list.Select(e => e.Name));
    }

    [Fact]
    public void Modified_extension_and_type_sorts()
    {
        var list = new List<FileEntry> { F("x.md", modified: 3), F("y.cs", modified: 1), F("z.css", modified: 2) };
        EntrySorter.Sort(list, new SortSpec(SortColumn.Modified, false));
        Assert.Equal(["y.cs", "z.css", "x.md"], list.Select(e => e.Name));
        EntrySorter.Sort(list, new SortSpec(SortColumn.Extension, false));
        Assert.Equal(["y.cs", "z.css", "x.md"], list.Select(e => e.Name));
        EntrySorter.Sort(list, new SortSpec(SortColumn.Type, false));
        Assert.Equal(["y.cs", "z.css", "x.md"], list.Select(e => e.Name)); // "C# source" < "CSS stylesheet" < "Markdown"
    }

    [Fact]
    public void Location_sort_uses_supplied_text()
    {
        var a = new FileEntry("r", "b/dir", "1.txt", false);
        var b = new FileEntry("r", "a/dir", "2.txt", false);
        var list = new List<FileEntry> { a, b };
        EntrySorter.Sort(list, new SortSpec(SortColumn.Location, false));
        Assert.Equal([b, a], list);
        EntrySorter.Sort(list, new SortSpec(SortColumn.Location, false), e => e == a ? "A" : "Z");
        Assert.Equal([a, b], list);
    }

    [Fact]
    public void Relevance_keeps_given_order()
    {
        var list = new List<FileEntry> { F("c"), D("dir"), F("a") };
        EntrySorter.Sort(list, new SortSpec(SortColumn.Relevance, false));
        Assert.Equal(["dir", "c", "a"], list.Select(e => e.Name));
        EntrySorter.Sort(list, new SortSpec(SortColumn.Relevance, false, FoldersFirst: false));
        Assert.Equal(["dir", "c", "a"], list.Select(e => e.Name));
    }
}
