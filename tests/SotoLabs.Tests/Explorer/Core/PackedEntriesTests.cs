using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class PackedEntriesTests
{
    private static byte[] Meta(params double[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

    [Fact]
    public void SplitNames_splits_on_NUL()
    {
        Assert.Empty(PackedEntries.SplitNames(""));
        Assert.Equal(["a"], PackedEntries.SplitNames("a"));
        Assert.Equal(["a", "b c", "d"], PackedEntries.SplitNames("a\0b c\0d"));
    }

    [Fact]
    public void Listing_round_trip_keeps_names_and_kinds()
    {
        string[] names = ["src", "README.md", ".gitignore", "名前 🚀.txt"];
        var entries = PackedEntries.FromListing("r", "Projects", string.Join('\0', names), "dfff");
        Assert.Equal(names, entries.Select(e => e.Name));
        Assert.Equal([true, false, false, false], entries.Select(e => e.IsDirectory));
        Assert.All(entries, e => Assert.Equal("Projects", e.ParentPath));
        Assert.All(entries, e => Assert.Equal("r", e.RootId));
        Assert.Equal("Projects/src", entries[0].Path);
    }

    [Fact]
    public void Listing_with_fewer_kinds_than_names_stops_at_the_shorter()
    {
        var entries = PackedEntries.FromListing("r", "", "a\0b\0c", "fd");
        Assert.Equal(["a", "b"], entries.Select(e => e.Name));
        Assert.Empty(PackedEntries.FromListing("r", "", "", ""));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("..\\..\\x")]
    [InlineData("/etc")]
    public void Listing_drops_names_that_could_pose_as_paths(string bad)
    {
        var entries = PackedEntries.FromListing("r", "dir", $"ok1\0{bad}\0ok2", "fff");
        Assert.Equal(["ok1", "ok2"], entries.Select(e => e.Name));
        Assert.All(entries, e => Assert.True(EntryPathIsInside(e.Path, "dir")));
    }

    private static bool EntryPathIsInside(string path, string dir) =>
        SotoLabs.Explorer.Models.EntryPath.IsWithin(path, dir) && SotoLabs.Explorer.Models.EntryPath.Normalize(path) == path;

    [Fact]
    public void Malicious_but_valid_names_are_kept_verbatim()
    {
        var entries = PackedEntries.FromListing("r", "", string.Join('\0', MaliciousNames), new string('f', MaliciousNames.Length));
        Assert.Equal(MaliciousNames, entries.Select(e => e.Name));
    }

    [Fact]
    public void Walk_round_trip_splits_paths_and_applies_metadata()
    {
        var names = string.Join('\0', "src", "src/Program.cs", "src/Deep/x.txt", "top.md");
        var meta = Meta(double.NaN, double.NaN, 120, 1_700_000_000_000, 7, double.NaN, 0, 5);
        var entries = PackedEntries.FromWalk("r", names, "dfff", meta);
        Assert.Equal(["src", "src/Program.cs", "src/Deep/x.txt", "top.md"], entries.Select(e => e.Path));
        Assert.Equal(["", "src", "src/Deep", ""], entries.Select(e => e.ParentPath));
        Assert.True(entries[0].IsDirectory);
        Assert.Null(entries[0].Size);
        Assert.Equal(120, entries[1].Size);
        Assert.Equal(1_700_000_000_000, entries[1].ModifiedMs);
        Assert.Equal(7, entries[2].Size);
        Assert.Null(entries[2].ModifiedMs);
        Assert.Equal(0, entries[3].Size);
        Assert.Equal(5, entries[3].ModifiedMs);
    }

    [Fact]
    public void Walk_without_or_with_short_metadata_leaves_sizes_unknown()
    {
        var none = PackedEntries.FromWalk("r", "a\0b", "ff", null);
        Assert.All(none, e => Assert.Null(e.Size));
        var shortMeta = PackedEntries.FromWalk("r", "a\0b", "ff", Meta(3, 4));
        Assert.Equal(3, shortMeta[0].Size);
        Assert.Null(shortMeta[1].Size);
        // A trailing partial double is ignored rather than misread.
        var odd = PackedEntries.FromWalk("r", "a", "f", [.. Meta(9, 10), 0xFF, 0xFF, 0xFF]);
        Assert.Equal(9, odd[0].Size);
    }

    [Fact]
    public void Negative_size_marks_a_metadata_error()
    {
        var entry = PackedEntries.FromWalk("r", "a", "f", Meta(-1, double.NaN)).Single();
        Assert.True(entry.MetadataError);
        Assert.Null(entry.Size);
        var e2 = File("b");
        PackedEntries.Apply(e2, double.NaN, 123);
        Assert.Null(e2.Size);
        Assert.Null(e2.ModifiedMs);
        Assert.False(e2.MetadataError);
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("../../etc/passwd")]
    [InlineData("a/../../b.txt")]
    [InlineData("./a.txt")]
    [InlineData("a//b.txt")]
    [InlineData("dir\\..\\..\\x.txt")]
    [InlineData("a/..")]
    [InlineData("a/.")]
    [InlineData("a/")]
    public void Walk_drops_entries_whose_path_is_not_a_clean_relative_path(string bad)
    {
        var entries = PackedEntries.FromWalk("r", $"ok/a.txt\0{bad}\0ok/b.txt", "fff", null);
        Assert.Equal(["ok/a.txt", "ok/b.txt"], entries.Select(e => e.Path));
    }

    [Fact]
    public void Walk_entries_never_escape_the_root()
    {
        string[] paths = ["a", "a/b", "a/../..", "..", "x/../../y", "x\\..\\y", "ok/./z", "\0", "q/\u202E../r"];
        var entries = PackedEntries.FromWalk("r", string.Join('\0', paths), new string('f', paths.Length + 1), null);
        Assert.All(entries, e =>
        {
            Assert.Equal(e.Path, SotoLabs.Explorer.Models.EntryPath.Normalize(e.Path));
            Assert.DoesNotContain("..", SotoLabs.Explorer.Models.EntryPath.Segments(e.Path));
        });
        Assert.Equal(["a", "a/b", "q/\u202E../r"], entries.Select(e => e.Path));

        // A leading slash only means "from the root": the entry stays inside it.
        Assert.Equal("abs.txt", PackedEntries.FromWalk("r", "/abs.txt", "f", null).Single().Path);
    }

    [Fact]
    public void Walk_with_many_entries_in_one_folder_is_consistent()
    {
        var names = string.Join('\0', Enumerable.Range(0, 1000).Select(i => $"deep/dir/f{i}.txt").Append("../bad").Append("deep/dir/last.txt"));
        var entries = PackedEntries.FromWalk("r", names, new string('f', 1002), null);
        Assert.Equal(1001, entries.Count);
        Assert.All(entries, e => Assert.Equal("deep/dir", e.ParentPath));
    }

    [Fact]
    public void Doubles_reads_little_endian_pairs()
    {
        Assert.True(PackedEntries.Doubles(null).IsEmpty);
        Assert.True(PackedEntries.Doubles([1, 2, 3]).IsEmpty);
        Assert.Equal([1.5, -2], PackedEntries.Doubles(Meta(1.5, -2)).ToArray());
    }
}
