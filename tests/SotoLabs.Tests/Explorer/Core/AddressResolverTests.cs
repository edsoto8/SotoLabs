using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class AddressResolverTests
{
    private static readonly IReadOnlyList<MountedLocation> Mounts =
    [
        Mount("m1", "Projects"),
        Mount("m2", "Documents", label: "Docs"),
    ];

    private static AddressTarget? Resolve(string text, string currentRoot = "", string currentPath = "") =>
        AddressResolver.Resolve(text, Mounts, currentRoot, currentPath, out _);

    private static string? Error(string text, string currentRoot = "", string currentPath = "")
    {
        var target = AddressResolver.Resolve(text, Mounts, currentRoot, currentPath, out var error);
        Assert.Null(target);
        Assert.False(string.IsNullOrWhiteSpace(error));
        return error;
    }

    [Theory]
    [InlineData("Projects", "m1", "")]
    [InlineData("projects", "m1", "")]
    [InlineData("Projects/", "m1", "")]
    [InlineData("Projects/SotoLabs/src", "m1", "SotoLabs/src")]
    [InlineData("  Projects/SotoLabs  ", "m1", "SotoLabs")]
    [InlineData("/Projects/x", "m1", "x")]
    [InlineData("Projects\\a\\b", "m1", "a/b")]
    [InlineData("Projects//a///b/", "m1", "a/b")]
    [InlineData("Projects/a/../b", "m1", "b")]
    [InlineData("Projects/a/./b", "m1", "a/b")]
    [InlineData("Docs/letters", "m2", "letters")]
    [InlineData("Documents/letters", "m2", "letters")]
    [InlineData("DOCS", "m2", "")]
    public void Location_names_resolve_to_mounted_roots(string text, string root, string path)
    {
        Assert.Equal(new AddressTarget(root, path), Resolve(text));
        Assert.Equal(new AddressTarget(root, path), Resolve(text, "m2", "elsewhere"));
    }

    [Theory]
    [InlineData("src", "m1", "SotoLabs/src")]
    [InlineData("src/Pages", "m1", "SotoLabs/src/Pages")]
    [InlineData(".", "m1", "SotoLabs")]
    [InlineData("..", "m1", "")]
    [InlineData("../Other", "m1", "Other")]
    [InlineData("..\\Other", "m1", "Other")]
    [InlineData("/", "m1", "")]
    [InlineData("/x/y", "m1", "x/y")]
    [InlineData("/etc/passwd", "m1", "etc/passwd")]
    public void Other_text_is_relative_to_the_current_folder(string text, string root, string path) =>
        Assert.Equal(new AddressTarget(root, path), Resolve(text, "m1", "SotoLabs"));

    [Theory]
    [InlineData("Projects/..")]
    [InlineData("Projects/../..")]
    [InlineData("Projects/../Documents")]
    [InlineData("Projects/a/../../..")]
    [InlineData("Docs\\..\\..\\Windows")]
    public void Paths_above_a_named_root_are_rejected(string text)
    {
        var error = Error(text);
        Assert.Contains("above", error);
    }

    [Theory]
    [InlineData("../..")]
    [InlineData("../../x")]
    [InlineData("/..")]
    [InlineData("a/../../..")]
    public void Relative_paths_above_the_current_root_are_rejected(string text) => Assert.Contains("above", Error(text, "m1", "SotoLabs"));

    [Theory]
    [InlineData("C:\\Users\\me\\Documents")]
    [InlineData("c:")]
    [InlineData("D:/data")]
    [InlineData("~")]
    [InlineData("~/Documents")]
    [InlineData("~\\Documents")]
    [InlineData("\\\\server\\share")]
    [InlineData("//server/share")]
    public void Operating_system_paths_are_rejected_with_a_hint(string text)
    {
        var error = Error(text, "m1", "SotoLabs");
        Assert.Contains("disk paths", error);
        Assert.Contains("Projects", error);
    }

    [Fact]
    public void Disk_path_hint_works_without_mounts()
    {
        AddressResolver.Resolve("C:\\x", [], "", "", out var error);
        Assert.Contains("Documents", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_input_asks_for_a_path(string text) => Assert.Contains("Type a path", Error(text, "m1", ""));

    [Fact]
    public void Unknown_location_without_a_current_folder_is_an_error()
    {
        Assert.Contains("\"Unknown\"", Error("Unknown/x"));
        Error("/");
    }

    [Theory]
    [InlineData("Projects/a\0b")]
    [InlineData("a\0")]
    public void NUL_is_rejected(string text) => Error(text, "m1", "");

    [Fact]
    public void Display_names_win_over_folder_names()
    {
        IReadOnlyList<MountedLocation> mounts = [Mount("a", "Work", label: "Archive"), Mount("b", "Archive")];
        Assert.Equal("a", AddressResolver.MatchMount("archive", mounts)!.Id);
        Assert.Equal("a", AddressResolver.MatchMount("Work", mounts)!.Id);
        Assert.Null(AddressResolver.MatchMount("nothing", mounts));
    }

    public static TheoryData<string> HostileInputs() =>
    [
        "..", "../..", "/../..", "Projects/../../..", "Projects/..\\..", "~", "~/x", "C:\\", "\\\\?\\C:\\", "file:///etc/passwd",
        "%2e%2e/%2e%2e", "Projects/%2e%2e", "\u202E../..", "....//....//", "Docs/../../Projects", "/", "", "a/b/c/../../../..",
        "Projects/" + new string('x', 5000),
    ];

    [Theory]
    [MemberData(nameof(HostileInputs))]
    public void Resolved_targets_are_always_canonical_paths_inside_a_known_root(string text)
    {
        var target = AddressResolver.Resolve(text, Mounts, "m1", "SotoLabs", out var error);
        if (target is null)
        {
            Assert.NotNull(error);
            return;
        }

        Assert.Contains(target.RootId, new[] { "m1", "m2" });
        Assert.Equal(target.Path, EntryPath.Normalize(target.Path));
        Assert.DoesNotContain("..", EntryPath.Segments(target.Path));
    }

    [Fact]
    public void Suggestions_for_a_bare_word_use_the_current_folder()
    {
        Assert.Equal((null, "Pro"), AddressResolver.SuggestionContext("Pro", Mounts, "", ""));
        Assert.Equal((new AddressTarget("m1", "SotoLabs"), "sr"), AddressResolver.SuggestionContext("sr", Mounts, "m1", "SotoLabs"));
    }

    [Theory]
    [InlineData("Projects/sot", "m1", "", "sot")]
    [InlineData("Projects/SotoLabs/", "m1", "SotoLabs", "")]
    [InlineData("Projects\\so", "m1", "", "so")]
    [InlineData("Docs/a/b", "m2", "a", "b")]
    [InlineData("/sr", "m1", "", "sr")]
    [InlineData("src/Pa", "m1", "SotoLabs/src", "Pa")]
    public void Suggestions_split_folder_and_partial_name(string text, string root, string folder, string partial)
    {
        var (target, part) = AddressResolver.SuggestionContext(text, Mounts, "m1", "SotoLabs");
        Assert.Equal(new AddressTarget(root, folder), target);
        Assert.Equal(partial, part);
    }

    [Fact]
    public void Suggestions_never_list_folders_above_a_root()
    {
        var (target, partial) = AddressResolver.SuggestionContext("Projects/../../x", Mounts, "m1", "SotoLabs");
        Assert.Null(target);
        Assert.Equal("x", partial);
        Assert.Null(AddressResolver.SuggestionContext("../../../a", Mounts, "m1", "SotoLabs").Folder);
        Assert.Null(AddressResolver.SuggestionContext("C:/Users/a", Mounts, "m1", "SotoLabs").Folder);
        Assert.Null(AddressResolver.SuggestionContext("/x", Mounts, "", "").Folder);
    }
}
