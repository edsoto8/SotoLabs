using SotoLabs.Explorer.Models;

namespace SotoLabs.Tests.Explorer.Core;

public class EntryPathTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("/", "")]
    [InlineData("\\", "")]
    [InlineData(".", "")]
    [InlineData("./", "")]
    [InlineData("a", "a")]
    [InlineData("a/b", "a/b")]
    [InlineData("/a/b/", "a/b")]
    [InlineData("a//b///c", "a/b/c")]
    [InlineData("a\\b\\c", "a/b/c")]
    [InlineData("a\\/b", "a/b")]
    [InlineData("./a/./b/.", "a/b")]
    [InlineData("a/../b", "b")]
    [InlineData("a/b/..", "a")]
    [InlineData("a/b/../..", "")]
    [InlineData("a/./../b", "b")]
    [InlineData("a/b/../../c/d/../e", "c/e")]
    public void Normalize_cleans_separators_dots_and_resolves_parents_inside_the_root(string? input, string expected) =>
        Assert.Equal(expected, EntryPath.Normalize(input));

    [Theory]
    [InlineData("..")]
    [InlineData("../")]
    [InlineData("/..")]
    [InlineData("../a")]
    [InlineData("a/../..")]
    [InlineData("a/../../b")]
    [InlineData("a/b/../../../etc/passwd")]
    [InlineData("..\\..\\Windows\\System32")]
    [InlineData("\\..\\")]
    [InlineData("./../a")]
    [InlineData("a//..//..//b")]
    public void Normalize_rejects_anything_that_climbs_above_the_root(string input) =>
        Assert.Null(EntryPath.Normalize(input));

    [Theory]
    [InlineData("a\0b")]
    [InlineData("\0")]
    [InlineData("a/b\0/../c")]
    [InlineData("\0/..")]
    public void Normalize_rejects_NUL(string input) => Assert.Null(EntryPath.Normalize(input));

    [Theory]
    [InlineData("/etc/passwd", "etc/passwd")]
    [InlineData("C:\\Windows\\System32", "C:/Windows/System32")]
    [InlineData("\\\\server\\share\\x", "server/share/x")]
    [InlineData("~/Documents", "~/Documents")]
    [InlineData("file:///etc/passwd", "file:/etc/passwd")]
    public void Absolute_looking_paths_become_relative_paths_inside_the_root(string input, string expected)
    {
        // There is no notion of an absolute path: whatever is typed stays below the mounted root.
        Assert.Equal(expected, EntryPath.Normalize(input));
    }

    [Theory]
    [InlineData("...", "...")]
    [InlineData("a/.../b", "a/.../b")]
    [InlineData(".. /x", ".. /x")]
    [InlineData("%2e%2e/x", "%2e%2e/x")]
    [InlineData("%2e%2e%2f", "%2e%2e%2f")]
    [InlineData("\uFF0E\uFF0E/x", "\uFF0E\uFF0E/x")]
    [InlineData(".git/config", ".git/config")]
    public void Dot_lookalikes_and_encoded_dots_are_plain_names(string input, string expected)
    {
        // No URL-decoding or Unicode folding happens, so these can never be interpreted as "..".
        Assert.Equal(expected, EntryPath.Normalize(input));
    }

    [Fact]
    public void Normalize_keeps_unicode_and_very_long_names_intact()
    {
        var longName = new string('x', 10_000);
        Assert.Equal("名前/ünïcødé/🚀", EntryPath.Normalize("名前/ünïcødé/🚀"));
        Assert.Equal("evil\u202Etxt.exe", EntryPath.Normalize("evil\u202Etxt.exe"));
        Assert.Equal("a/" + longName, EntryPath.Normalize("a/" + longName));
        var deep = string.Join('/', Enumerable.Repeat("d", 5000));
        Assert.Equal(deep, EntryPath.Normalize(deep));
        Assert.Equal("", EntryPath.Normalize(deep + "/" + string.Join('/', Enumerable.Repeat("..", 5000))));
        Assert.Null(EntryPath.Normalize(deep + "/" + string.Join('/', Enumerable.Repeat("..", 5001))));
    }

    public static TheoryData<string> TrickyInputs() =>
    [
        "", "/", "a", "a/b", "../a", "a/..", "a/../..", "./.", "a\\..\\b", "//a//b//", "a/./b/../c", "...", "a/...", "x/../y/../z",
        "名前/..", "\u202E/..", "a b/c d", "a/b/c/../../..", "a/b/c/../../../..", "\\\\host\\..\\x", "C:\\..\\x", "%2e%2e",
    ];

    [Theory]
    [MemberData(nameof(TrickyInputs))]
    public void Normalized_paths_never_contain_dot_segments_empty_segments_or_backslashes(string input)
    {
        var result = EntryPath.Normalize(input);
        if (result is null) return;
        Assert.False(result.StartsWith('/'));
        Assert.False(result.EndsWith('/'));
        Assert.DoesNotContain('\\', result);
        Assert.DoesNotContain('\0', result);
        foreach (var segment in EntryPath.Segments(result))
        {
            Assert.True(EntryPath.IsValidName(segment), $"segment '{segment}' of '{result}'");
        }

        // Idempotent.
        Assert.Equal(result, EntryPath.Normalize(result));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a\0", false)]
    [InlineData("/", false)]
    [InlineData("...", true)]
    [InlineData(".gitignore", true)]
    [InlineData("a b", true)]
    [InlineData("<script>alert(1)</script>", false)]
    [InlineData("<script>alert(1)<\u2215script>", true)]
    [InlineData("名前", true)]
    [InlineData("C:", true)]
    public void IsValidName_accepts_only_single_entry_names(string? name, bool valid) =>
        Assert.Equal(valid, EntryPath.IsValidName(name));

    [Theory]
    [InlineData("", "a", "a")]
    [InlineData("a", "", "a")]
    [InlineData("", "", "")]
    [InlineData("a", "b", "a/b")]
    [InlineData("a/b", "c.txt", "a/b/c.txt")]
    public void Combine_joins_with_a_single_slash(string parent, string name, string expected) =>
        Assert.Equal(expected, EntryPath.Combine(parent, name));

    [Fact]
    public void Combine_does_not_validate_but_Normalize_keeps_the_result_inside_the_root()
    {
        Assert.Equal("a/..", EntryPath.Combine("a", ".."));
        Assert.Equal("", EntryPath.Normalize(EntryPath.Combine("a", "..")));
        Assert.Null(EntryPath.Normalize(EntryPath.Combine("", "..")));
    }

    [Theory]
    [InlineData("a/b/c", "a/b", "c")]
    [InlineData("a", "", "a")]
    [InlineData("", "", "")]
    [InlineData("dir/file.txt", "dir", "file.txt")]
    public void Parent_and_Name_split_at_the_last_slash(string path, string parent, string name)
    {
        Assert.Equal(parent, EntryPath.Parent(path));
        Assert.Equal(name, EntryPath.Name(path));
        Assert.Equal(path, EntryPath.Combine(EntryPath.Parent(path), EntryPath.Name(path)));
    }

    [Fact]
    public void Parent_chain_always_ends_at_the_root()
    {
        var path = "a/b/c/d";
        var seen = new List<string>();
        while (path.Length > 0)
        {
            path = EntryPath.Parent(path);
            seen.Add(path);
        }

        Assert.Equal(["a/b/c", "a/b", "a", ""], seen);
        Assert.Equal(EntryPath.Root, EntryPath.Parent(EntryPath.Root));
    }

    [Fact]
    public void Segments_of_root_is_empty()
    {
        Assert.Empty(EntryPath.Segments(""));
        Assert.Equal(["a"], EntryPath.Segments("a"));
        Assert.Equal(["a", "b", "c"], EntryPath.Segments("a/b/c"));
    }

    [Theory]
    [InlineData("File.TXT", "txt")]
    [InlineData("archive.tar.gz", "gz")]
    [InlineData(".gitignore", "")]
    [InlineData("noext", "")]
    [InlineData("trailing.", "")]
    [InlineData("..hidden", "hidden")]
    [InlineData("名前.Md", "md")]
    public void Extension_is_lower_case_without_dot(string name, string ext) => Assert.Equal(ext, EntryPath.Extension(name));

    [Theory]
    [InlineData("a.txt", "a")]
    [InlineData("a.b.c", "a.b")]
    [InlineData(".gitignore", ".gitignore")]
    [InlineData("noext", "noext")]
    public void WithoutExtension_strips_only_the_last_extension(string name, string expected) =>
        Assert.Equal(expected, EntryPath.WithoutExtension(name));

    [Theory]
    [InlineData("a/b", "a", true)]
    [InlineData("a", "a", true)]
    [InlineData("anything", "", true)]
    [InlineData("", "", true)]
    [InlineData("ab", "a", false)]
    [InlineData("a", "a/b", false)]
    [InlineData("A/b", "a", false)]
    [InlineData("a/b/c", "a/b", true)]
    public void IsWithin_matches_whole_segments_only(string path, string ancestor, bool expected) =>
        Assert.Equal(expected, EntryPath.IsWithin(path, ancestor));

    [Theory]
    [InlineData("Projects", "", "Projects")]
    [InlineData("Projects", "src/x", "Projects/src/x")]
    public void Display_prefixes_the_location_name(string root, string path, string expected) =>
        Assert.Equal(expected, EntryPath.Display(root, path));
}
