using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class MountServiceTests
{
    private readonly FakeJsModule js = new();
    private readonly BrowserFileSystemService fs;
    private readonly MountService mounts;
    private readonly Dictionary<string, string> status = new() { ["a"] = "connected", ["b"] = "connected" };

    public MountServiceTests()
    {
        js.On("capabilities", "{}")
            .On("checkMount", args => $"\"{status.GetValueOrDefault((string)args[0]!, "unavailable")}\"");
        fs = new BrowserFileSystemService(js);
        mounts = new MountService(fs);
    }

    private static string Info(string id, string name, string permission = "granted", long addedAt = 1, string kind = "Handle", string? label = null) =>
        $$"""{ "id": "{{id}}", "name": "{{name}}", "kind": "{{kind}}", "permission": "{{permission}}", "addedAt": {{addedAt}}, "files": 3, "label": {{(label is null ? "null" : $"\"{label}\"")}} }""";

    private static string Pick(string status, string? info = null) => $$"""{ "status": "{{status}}", "mount": {{info ?? "null"}}, "existing": false, "persisted": true }""";

    [Theory]
    [InlineData("granted", MountStatus.Unknown)]
    [InlineData("prompt", MountStatus.NeedsPermission)]
    [InlineData("denied", MountStatus.Denied)]
    [InlineData("unavailable", MountStatus.Unavailable)]
    [InlineData("", MountStatus.Unavailable)]
    public void Permission_maps_to_status(string permission, MountStatus expected) =>
        Assert.Equal(expected, MountService.PermissionToStatus(permission));

    [Fact]
    public void FromInfo_maps_kind_label_and_counts()
    {
        var snapshot = MountService.FromInfo(new MountInfo("id", "Folder", "Snapshot", "granted", 5, 12, "Label"));
        Assert.Equal(MountKind.Snapshot, snapshot.Kind);
        Assert.Equal(12, snapshot.SnapshotFiles);
        Assert.Equal("Label", snapshot.DisplayName);
        Assert.Equal(5, snapshot.AddedAt);
        Assert.Equal(MountStatus.Unknown, snapshot.Status);
        Assert.Equal(MountKind.Handle, MountService.FromInfo(new MountInfo("id", "F", "weird", "prompt", 0, 0, null)).Kind);
    }

    [Fact]
    public void Mounted_location_display_and_status_text()
    {
        Assert.Equal("Name", Mount("x", "Name", label: "   ").DisplayName);
        Assert.Equal("Label", Mount("x", "Name", label: "Label").DisplayName);
        Assert.True(Mount("x").IsAvailable);
        Assert.False(Mount("x", status: MountStatus.NeedsPermission).IsAvailable);
        Assert.Equal("Connected (read-only)", Mount("x").StatusText);
        Assert.Equal("Snapshot (selected files)", Mount("x", kind: MountKind.Snapshot).StatusText);
        Assert.Equal("Checking…", Mount("x", status: MountStatus.Unknown).StatusText);
        Assert.Contains("Unavailable", Mount("x", status: MountStatus.Unavailable).StatusText);
        Assert.Contains("denied", Mount("x", status: MountStatus.Denied).StatusText);
    }

    [Fact]
    public async Task Restore_orders_by_age_and_checks_only_granted_handles()
    {
        await fs.InitAsync();
        js.On("restoreMounts", $$"""{ "ok": true, "mounts": [ {{Info("b", "B", addedAt: 2)}}, {{Info("a", "A", "prompt", addedAt: 1)}} ] }""");
        var changed = 0;
        mounts.Changed += () => changed++;
        Assert.True(await mounts.RestoreAsync());
        Assert.Equal(["a", "b"], mounts.All.Select(m => m.Id));
        Assert.Equal(MountStatus.NeedsPermission, mounts.Find("a")!.Status);
        Assert.Equal(MountStatus.Connected, mounts.Find("b")!.Status);
        Assert.Equal(["b"], mounts.Connected.Select(m => m.Id));
        Assert.Equal(["b"], js.Calls.Where(c => c.Identifier == "checkMount").Select(c => (string)c.Args[0]!));
        Assert.Equal(1, changed);
        Assert.Null(mounts.LastError);
        Assert.Equal("A", mounts.NameOf("a"));
        Assert.Equal("Unknown location", mounts.NameOf("zzz"));
        Assert.Null(mounts.Find(null));
    }

    [Fact]
    public async Task Restore_failure_is_reported()
    {
        await fs.InitAsync();
        js.On("restoreMounts", """{ "ok": false, "message": "Storage blocked", "mounts": null }""");
        Assert.False(await mounts.RestoreAsync());
        Assert.Equal("Storage blocked", mounts.LastError);
        Assert.Empty(mounts.All);
    }

    [Fact]
    public async Task Adding_a_folder_twice_keeps_one_mount_and_cancel_adds_nothing()
    {
        await fs.InitAsync();
        js.On("pickDirectory", Pick("ok", Info("a", "A")));
        var (first, result) = await mounts.AddDirectoryAsync();
        Assert.True(result.Ok);
        Assert.Equal(MountStatus.Connected, first!.Status);
        var (second, _) = await mounts.AddDirectoryAsync();
        Assert.Same(first, second);
        Assert.Single(mounts.All);

        js.On("pickDirectory", Pick("cancelled"));
        var (none, cancelled) = await mounts.AddDirectoryAsync();
        Assert.Null(none);
        Assert.False(cancelled.Ok);
        Assert.Single(mounts.All);
    }

    [Fact]
    public async Task Reconnect_and_check_update_the_status()
    {
        await fs.InitAsync();
        js.On("pickSnapshot", Pick("ok", Info("b", "B", kind: "Snapshot")));
        await mounts.AddSnapshotAsync();
        status["b"] = "needsPermission";
        Assert.Equal(MountStatus.NeedsPermission, await mounts.CheckAsync("b"));

        js.On("requestPermission", "\"denied\"");
        Assert.Equal(MountStatus.Denied, await mounts.ReconnectAsync("b"));
        js.On("requestPermission", "\"granted\"");
        status["b"] = "connected";
        Assert.Equal(MountStatus.Connected, await mounts.ReconnectAsync("b"));
        Assert.Equal(MountStatus.Unavailable, await mounts.ReconnectAsync("missing"));
        Assert.Equal(MountStatus.Unavailable, await mounts.CheckAsync("missing"));
    }

    [Theory]
    [InlineData("  Work  ", "Work")]
    [InlineData("A", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("<script>alert(1)</script>", "<script>alert(1)</script>")]
    public async Task Rename_sets_a_trimmed_label_or_clears_it(string? label, string? expected)
    {
        await fs.InitAsync();
        js.On("pickDirectory", Pick("ok", Info("a", "A")));
        await mounts.AddDirectoryAsync();
        await mounts.RenameAsync("a", label);
        Assert.Equal(expected, mounts.Find("a")!.Label);
        var call = js.Calls.Single(c => c.Identifier == "setLabel");
        Assert.Equal(expected, call.Args[1]);
    }

    [Fact]
    public async Task Relocate_updates_the_name_and_status()
    {
        await fs.InitAsync();
        js.On("pickDirectory", Pick("ok", Info("a", "Old")));
        await mounts.AddDirectoryAsync();
        js.On("relocate", Pick("ok", Info("a", "New")));
        Assert.True((await mounts.RelocateAsync("a")).Ok);
        Assert.Equal("New", mounts.Find("a")!.Name);
    }

    [Fact]
    public async Task Removing_a_location_only_forgets_its_handle()
    {
        await fs.InitAsync();
        js.On("pickDirectory", Pick("ok", Info("a", "A")));
        await mounts.AddDirectoryAsync();
        js.Calls.Clear();
        await mounts.RemoveAsync("a");
        Assert.Empty(mounts.All);
        var call = Assert.Single(js.Calls);
        Assert.Equal("removeMount", call.Identifier);
        Assert.Equal(new object?[] { "a" }, call.Args);
    }

    [Fact]
    public void Reset_clears_without_calling_the_browser()
    {
        var changed = 0;
        mounts.Changed += () => changed++;
        mounts.Reset();
        Assert.Empty(mounts.All);
        Assert.Equal(1, changed);
        Assert.Empty(js.Calls);
    }

    [Theory]
    [InlineData(null, FsErrorKind.None)]
    [InlineData("NotFound", FsErrorKind.NotFound)]
    [InlineData("PermissionDenied", FsErrorKind.PermissionDenied)]
    [InlineData("SomethingElse", FsErrorKind.Other)]
    public void Browser_error_names_are_parsed(string? error, FsErrorKind expected) =>
        Assert.Equal(expected, BrowserFileSystemService.ParseError(error));
}

public class ProjectDetectorTests
{
    private static IReadOnlyList<ProjectMarker> Detect(params FileEntry[] entries) => ProjectDetector.Detect(entries);

    [Fact]
    public void Detects_markers_by_name_and_kind_in_rule_order()
    {
        var markers = Detect(File("README.md"), Dir(".git"), File("package.json"), File("SotoLabs.slnx"), File("App.csproj"), File("Dockerfile"),
            Dir(".github"), File("go.mod"), File("Cargo.toml"), File("pyproject.toml"), File("pom.xml"));
        Assert.Equal(["dotnet-solution", "dotnet-project", "node", "rust", "python", "go", "jvm", "docker", "git", "github", "readme"],
            markers.Select(m => m.Kind));
        Assert.Equal("SotoLabs.slnx", markers[0].Indicator);
        Assert.True(ProjectDetector.IsProjectRoot(markers));
    }

    [Fact]
    public void Kind_matters_a_folder_named_like_a_file_marker_is_ignored()
    {
        Assert.Empty(Detect(Dir("package.json"), File(".git"), Dir("App.csproj"), File(".github")));
    }

    [Fact]
    public void Each_kind_is_reported_once_with_the_first_indicator()
    {
        var markers = Detect(File("a.csproj"), File("b.fsproj"), File("requirements.txt"), File("setup.py"));
        Assert.Equal(["dotnet-project", "python"], markers.Select(m => m.Kind));
        Assert.Equal("a.csproj", markers[0].Indicator);
    }

    [Fact]
    public void A_lone_readme_is_not_a_project()
    {
        var markers = Detect(File("readme.MD"), File("notes.txt"));
        Assert.Equal("readme", Assert.Single(markers).Kind);
        Assert.False(ProjectDetector.IsProjectRoot(markers));
        Assert.False(ProjectDetector.IsProjectRoot(Detect()));
    }

    [Fact]
    public void Matching_is_by_exact_name_so_lookalikes_do_not_count()
    {
        Assert.Empty(Detect(File("package.json.bak"), File("Package.JSON"), File("my-go.mod"), File("Dockerfile.old"), File("<script>.sln.txt")));
    }
}

public class ExtensionSummaryTests
{
    [Fact]
    public void Groups_files_by_extension_by_count_then_name()
    {
        var rows = ExtensionSummary.Summarize(
        [
            File("a.cs", size: 10), File("b.CS", size: 5), File("c.md", size: 1), File("Makefile", size: 7), File("d.txt"), File("e.md"),
            File("f.cs", size: 1), Dir("folder.cs"),
        ]);
        Assert.Equal([("cs", 3, 16L), ("md", 2, 1L), ("(none)", 1, 7L), ("txt", 1, 0L)], rows.Select(r => (r.Extension, r.Count, r.Bytes)));
    }

    [Fact]
    public void Empty_input_gives_no_rows() => Assert.Empty(ExtensionSummary.Summarize([Dir("only-folders")]));
}
