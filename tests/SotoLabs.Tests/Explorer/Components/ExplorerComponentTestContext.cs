using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

/// <summary>
/// bUnit context for Explorer components: loose JS interop, an in-memory read-only file system,
/// navigation over it, and an <see cref="ExplorerInterop"/> that has been initialized (as the
/// page does before any dialog, palette or address bar can appear).
/// </summary>
public abstract class ExplorerComponentTestContext : BunitContext
{
    protected const string Root = "r1";
    protected readonly InMemoryFileSystem Fs = new();
    protected readonly ExplorerInterop Interop;
    protected readonly NavigationService Navigation;

    protected ExplorerComponentTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Fs.AddRoot(Root);
        Services.AddSingleton<IReadOnlyFileSystem>(Fs);
        Navigation = new NavigationService(Fs);
        Services.AddSingleton(Navigation);
        // Registered as an instance so the container never tries to dispose it synchronously.
        Interop = new ExplorerInterop(JSInterop.JSRuntime);
        Services.AddSingleton(Interop);
        Interop.InitAsync(default(ElementReference), new object()).GetAwaiter().GetResult();
    }

    protected static FileEntry File(string path, long? size = null, long? modifiedMs = null, string root = Root) =>
        new(root, EntryPath.Parent(path), EntryPath.Name(path), false) { Size = size, ModifiedMs = modifiedMs };

    protected static FileEntry Folder(string path, string root = Root) =>
        new(root, EntryPath.Parent(path), EntryPath.Name(path), true);

    protected static MountedLocation Mount(string id = Root, string name = "Projects", MountStatus status = MountStatus.Connected,
        MountKind kind = MountKind.Handle) =>
        new() { Id = id, Name = name, Status = status, Kind = kind };

    /// <summary>Phrases that would offer to change user files. Bookmark and location management is not a file operation.</summary>
    protected static readonly string[] FileWriteActions =
    [
        "delete", "rename", "new folder", "new file", "move to", "move file", "copy to", "cut", "paste", "edit file", "save file", "save as", "save changes", "overwrite", "trash",
    ];

    /// <summary>Asserts that no actionable control (button, link, menu item, option, tab) offers a file-changing action.</summary>
    protected static void AssertNoFileWriteActions<T>(IRenderedComponent<T> cut) where T : IComponent =>
        AssertNoFileWriteActions(cut.FindAll("button, a, input[type=button], input[type=submit], [role=menuitem], [role=option], [role=tab], [role=treeitem]"));

    protected static void AssertNoFileWriteActions(IEnumerable<AngleSharp.Dom.IElement> controls)
    {
        foreach (var control in controls)
        {
            var text = (control.TextContent + " " + control.GetAttribute("aria-label") + " " + control.GetAttribute("title")).ToLowerInvariant();
            foreach (var phrase in FileWriteActions)
            {
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(text, $@"\b{System.Text.RegularExpressions.Regex.Escape(phrase)}\b"),
                    $"Control offers a file-changing action ('{phrase}'): {control.OuterHtml}");
            }
        }
    }
}
