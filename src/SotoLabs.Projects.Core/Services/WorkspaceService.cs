using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>Workspace operations.</summary>
public sealed class WorkspaceService(ProjectStore store)
{
    public Workspace Create(string name, string description = "", string icon = "", string color = "blue")
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A workspace needs a name.", nameof(name));
        return store.Mutate("Create workspace", scope => CreateIn(scope, name, description, icon, color));
    }

    internal static Workspace CreateIn(ChangeScope scope, string name, string description = "", string icon = "", string color = "blue") =>
        scope.Add(new Workspace
        {
            Name = name.Trim(),
            Description = description.Trim(),
            Icon = icon.Trim(),
            Color = Palette.OrDefault(color),
            Position = Ordering.After(scope.Store.Workspaces.Values.Select(w => w.Position)),
        });

    public void Update(Workspace workspace, string name, string description, string icon, string color) =>
        store.Mutate("Edit workspace", scope =>
        {
            scope.Touch(workspace);
            if (!string.IsNullOrWhiteSpace(name)) workspace.Name = name.Trim();
            workspace.Description = description.Trim();
            workspace.Icon = icon.Trim();
            workspace.Color = Palette.OrDefault(color);
        });

    public void Rename(Workspace workspace, string name) =>
        Update(workspace, name, workspace.Description, workspace.Icon, workspace.Color);

    /// <summary>Copies a workspace with all its active boards, lists and cards.</summary>
    public Workspace Duplicate(Workspace workspace) =>
        store.Mutate("Duplicate workspace", scope =>
        {
            var copy = CreateIn(scope, workspace.Name + " (copy)", workspace.Description, workspace.Icon, workspace.Color);
            foreach (var board in store.BoardsIn(workspace.Id).Where(b => !b.IsArchived).ToList())
            {
                var boardCopy = BoardService.DuplicateIn(scope, board, copy.Id, board.Name, includeCards: true);
                boardCopy.IsFavorite = board.IsFavorite;
                boardCopy.Position = board.Position;
            }
            return copy;
        });

    public void Archive(Workspace workspace) =>
        store.Mutate("Archive workspace", scope =>
        {
            scope.Touch(workspace);
            workspace.IsArchived = true;
            workspace.ArchivedAt = scope.Now;
        });

    public void Restore(Workspace workspace) =>
        store.Mutate("Restore workspace", scope =>
        {
            scope.Touch(workspace);
            workspace.IsArchived = false;
            workspace.ArchivedAt = null;
        });

    /// <summary>Permanently deletes a workspace and every board in it (archived boards included).</summary>
    public void Delete(Workspace workspace) =>
        store.Mutate("Delete workspace", scope =>
        {
            foreach (var board in store.BoardsIn(workspace.Id).ToList()) BoardService.DeleteIn(scope, board);
            scope.Remove(workspace);
        });

    public void Move(Workspace workspace, int index) =>
        store.Mutate("Reorder workspaces", scope =>
        {
            var siblings = store.OrderedWorkspaces().Where(w => w.Id != workspace.Id && !w.IsArchived).ToList();
            Ordering.Place(scope, workspace, siblings, index, w => w.Position, (w, p) => w.Position = p);
        });

    /// <summary>
    /// Creates the first-run data: a "Personal" workspace with a getting-started board. Does nothing if
    /// any workspace exists. Not undoable.
    /// </summary>
    public bool EnsureDefaultWorkspace()
    {
        if (store.Workspaces.Count > 0) return false;
        store.Mutate("Create default workspace", scope =>
        {
            var personal = CreateIn(scope, "Personal", "Your personal projects and tasks.", "🏠", "blue");
            var basic = TemplateService.Find(store, Defaults.BasicTemplateId)!;
            var board = TemplateService.Instantiate(scope, basic, personal.Id, "Getting Started", includeCards: false);
            board.IsFavorite = true;
            board.Description = "A sample board. Rename it, change it, or delete it when you are ready.";
            var lists = store.ListsOf(board.Id);
            var label = board.Labels.ToDictionary(l => l.Name, l => l.Id);
            void Add(int list, string title, string description, Priority priority = Priority.None, params string[] labels)
            {
                var card = CardOps.Create(scope, lists[list], title);
                card.Description = description;
                card.Priority = priority;
                card.LabelIds = labels.Select(l => label[l]).ToList();
            }
            Add(0, "Drag me to another list", "Press and drag a card (long-press on touch screens). With the keyboard, focus a card and press **Shift + Arrow keys** to move it.", Priority.Low, "Personal");
            Add(0, "Click a card to open its details", "Cards have a description (with lightweight *Markdown*), labels, priority, dates, checklists, attachments, custom fields and comments.\n\nChanges save automatically.");
            Add(1, "Add your own lists and cards", "Use **+ Add a card** at the bottom of a list, or press **N**. Add a list with **+ Add another list** on the right.", Priority.Medium, "Feature");
            Add(1, "Try the other views", "Switch between **Board**, **Table**, **Calendar**, **Timeline** and **Dashboard** from the toolbar. They all show the same cards.", Priority.None, "Documentation");
            Add(2, "Press ? for keyboard shortcuts", "`/` searches, `F` opens filters, `Ctrl+Z` undoes.", Priority.None, "Documentation");
            Add(4, "Your data stays in this browser", "Everything is stored in this browser's IndexedDB. Clearing site data removes it, so export a backup from **Settings** now and then.", Priority.High, "Research");
            var checklistCard = CardOps.Create(scope, lists[1], "Set up my first project");
            checklistCard.Checklists.Add(new Checklist
            {
                Title = "First steps",
                Items =
                [
                    new ChecklistItem { Text = "Create a workspace" },
                    new ChecklistItem { Text = "Create a board from a template" },
                    new ChecklistItem { Text = "Export a backup" },
                ],
            });
            checklistCard.DueDate = scope.Today.AddDays(3);
        }, undoable: false);
        return true;
    }
}
