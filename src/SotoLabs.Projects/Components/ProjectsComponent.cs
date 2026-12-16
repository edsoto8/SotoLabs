using Microsoft.AspNetCore.Components;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;
using SotoLabs.Projects.Services;

namespace SotoLabs.Projects.Components;

/// <summary>
/// Base for page-level components: injects the store and services and re-renders when data or UI state
/// changes. Small child components (cards, list columns) do not subscribe; they get parameters instead.
/// </summary>
public abstract class ProjectsComponent : ComponentBase, IDisposable
{
    [Inject] protected ProjectStore Store { get; set; } = null!;
    [Inject] protected UiState Ui { get; set; } = null!;
    [Inject] protected ProjectsApp App { get; set; } = null!;
    [Inject] protected WorkspaceService Workspaces { get; set; } = null!;
    [Inject] protected BoardService Boards { get; set; } = null!;
    [Inject] protected ListService Lists { get; set; } = null!;
    [Inject] protected CardService Cards { get; set; } = null!;
    [Inject] protected TemplateService Templates { get; set; } = null!;
    [Inject] protected ProjectsJs Js { get; set; } = null!;
    [Inject] protected NavigationManager Nav { get; set; } = null!;

    protected override void OnInitialized()
    {
        Store.Changed += OnStoreChanged;
        Ui.Changed += OnUiChanged;
    }

    protected virtual void OnStoreChanged() => InvokeAsync(StateHasChanged);

    protected virtual void OnUiChanged() => InvokeAsync(StateHasChanged);

    /// <summary>Runs a store operation and reports a validation error as a toast instead of crashing.</summary>
    protected bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (ArgumentException ex)
        {
            Ui.ShowToast(ex.Message, ToastKind.Error);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            Ui.ShowToast(ex.Message, ToastKind.Error);
            return false;
        }
    }

    public virtual void Dispose()
    {
        Store.Changed -= OnStoreChanged;
        Ui.Changed -= OnUiChanged;
        GC.SuppressFinalize(this);
    }
}
