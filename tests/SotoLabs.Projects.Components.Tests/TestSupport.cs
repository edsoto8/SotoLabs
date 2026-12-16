using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;
using SotoLabs.Projects.Services;

namespace SotoLabs.Projects.ComponentTests;

/// <summary>A clock the test controls. Defaults to 2026-03-10 09:00 at UTC+0.</summary>
public sealed class FakeClock : IClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Lets time pass, so the next edit gets a newer UpdatedAt (tiles re-render on that).</summary>
    public void Advance(TimeSpan? by = null) => Now = Now.Add(by ?? TimeSpan.FromSeconds(1));
}

/// <summary>
/// A bUnit context wired like the app: <c>AddProjectsApp()</c> with a fake clock and loose JS interop
/// (every call to <c>projects.js</c> succeeds and returns a default value unless a test sets it up).
/// Data is seeded through the real store and services.
/// </summary>
public abstract class ProjectsTestContext : BunitContext, IAsyncLifetime
{
    public const string ModulePath = "./_content/SotoLabs.Projects/projects.js";

    protected ProjectsTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Module = JSInterop.SetupModule(ModulePath);
        Services.AddProjectsApp();
        Services.AddSingleton<IClock>(Clock);
    }

    // ProjectsApp only implements IAsyncDisposable, so the container must be disposed asynchronously.
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await base.DisposeAsync();

    protected FakeClock Clock { get; } = new();
    protected BunitJSModuleInterop Module { get; }

    protected ProjectStore Store => Services.GetRequiredService<ProjectStore>();
    protected UiState Ui => Services.GetRequiredService<UiState>();
    protected WorkspaceService Workspaces => Services.GetRequiredService<WorkspaceService>();
    protected BoardService Boards => Services.GetRequiredService<BoardService>();
    protected ListService Lists => Services.GetRequiredService<ListService>();
    protected CardService Cards => Services.GetRequiredService<CardService>();

    protected DateOnly Today => DateOnly.FromDateTime(Clock.Now.DateTime);

    /// <summary>Creates a workspace with a Basic Kanban board (Backlog, To Do, In Progress, Review, Done).</summary>
    protected (Workspace Workspace, Board Board) CreateBoard(string workspace = "Team", string board = "Roadmap")
    {
        var ws = Workspaces.Create(workspace);
        return (ws, Boards.Create(ws.Id, board));
    }

    protected BoardList List(Board board, string name) => Store.ActiveListsOf(board.Id).First(l => l.Name == name);

    protected static Label Label(Board board, string name) => board.Labels.First(l => l.Name == name);
}
