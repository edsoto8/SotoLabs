using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class PersistenceBatchTests
{
    private static TestApp Clean()
    {
        var app = new TestApp();
        app.Store.TakeDirty();
        return app;
    }

    [Fact]
    public void TakeDirty_AfterSetup_ContainsEverythingCreated()
    {
        var app = new TestApp();
        var batch = app.Store.TakeDirty();
        Assert.Contains((EntityKind.Workspace, app.Workspace.Id), batch.Puts.Select(p => (p.Kind, p.Id)));
        Assert.Contains((EntityKind.Board, app.Board.Id), batch.Puts.Select(p => (p.Kind, p.Id)));
        Assert.Equal(5, batch.Puts.Count(p => p.Kind == EntityKind.List));
        Assert.Contains(batch.Activity, a => a.Action == ActivityAction.BoardCreated);
        Assert.Empty(batch.Deletes);
        Assert.True(app.Store.TakeDirty().IsEmpty);
    }

    [Fact]
    public void TakeDirty_ReturnsPutsForChangedEntitiesWithCurrentJson()
    {
        var app = Clean();
        var card = app.AddCard("To Do", "A");
        var batch = app.Store.TakeDirty();
        Assert.Equal([(EntityKind.Board, app.Board.Id), (EntityKind.Card, card.Id)],
            batch.Puts.Select(p => (p.Kind, p.Id)).OrderBy(p => p.Kind));
        var json = batch.Puts.Single(p => p.Kind == EntityKind.Card).Json;
        Assert.Equal(ProjectJson.Serialize(app.Card(card.Id)), json);
        Assert.Equal(card.Id, ((TaskCard)ProjectJson.Deserialize(EntityKind.Card, json)).Id);
        Assert.Equal([ActivityAction.CardCreated], batch.Activity.Select(a => a.Action));
        Assert.False(app.Store.HasPendingChanges);
    }

    [Fact]
    public void SingleCardEdit_DirtiesOnlyThatCard()
    {
        var app = new TestApp();
        for (var i = 0; i < 20; i++) app.AddCard("To Do", "Card " + i);
        var target = app.Store.ActiveCardsIn(app.List("To Do").Id)[7];
        app.Store.TakeDirty();
        app.Cards.Rename(target, "Edited");
        var batch = app.Store.TakeDirty();
        Assert.Equal([(EntityKind.Card, target.Id)], batch.Puts.Select(p => (p.Kind, p.Id)));
        Assert.Single(batch.Activity);
    }

    [Fact]
    public void Move_DirtiesOnlyTheMovedCard()
    {
        var app = new TestApp();
        for (var i = 0; i < 10; i++) app.AddCard("To Do", "Card " + i);
        var card = app.Store.ActiveCardsIn(app.List("To Do").Id)[0];
        app.Store.TakeDirty();
        app.Cards.Move(card, card.ListId, 5);
        Assert.Equal([card.Id], app.Store.TakeDirty().Puts.Select(p => p.Id));
    }

    [Fact]
    public void TakeDirty_ReturnsDeletesForRemovedEntities()
    {
        var app = new TestApp();
        var a = app.AddCard("Review", "A");
        var b = app.AddCard("Review", "B");
        var listId = app.List("Review").Id;
        app.Store.TakeDirty();
        app.Lists.Delete(app.List("Review"));
        var batch = app.Store.TakeDirty();
        Assert.Empty(batch.Puts);
        Assert.Equal(
            new[] { (EntityKind.List, listId), (EntityKind.Card, a.Id), (EntityKind.Card, b.Id) }.OrderBy(x => x.Item1).ThenBy(x => x.Item2, StringComparer.Ordinal),
            batch.Deletes.OrderBy(x => x.Kind).ThenBy(x => x.Id, StringComparer.Ordinal));
    }

    [Fact]
    public void Undo_MarksRestoredAndRemovedEntitiesDirty()
    {
        var app = Clean();
        var card = app.AddCard("To Do", "A");
        app.Store.TakeDirty();
        app.Store.Undo();
        var batch = app.Store.TakeDirty();
        Assert.Equal([(EntityKind.Card, card.Id)], batch.Deletes.Select(d => (d.Kind, d.Id)));
        Assert.Equal([(EntityKind.Board, app.Board.Id)], batch.Puts.Select(p => (p.Kind, p.Id)));
        app.Store.Redo();
        batch = app.Store.TakeDirty();
        Assert.Equal(2, batch.Puts.Count);
        Assert.Empty(batch.Deletes);
    }

    [Fact]
    public void ReturnBatch_RequeuesEverything()
    {
        var app = Clean();
        var card = app.AddCard("To Do", "A");
        var failed = app.Store.TakeDirty();
        Assert.False(app.Store.HasPendingChanges);
        app.Cards.Rename(app.Card(card.Id), "B"); // a newer change made while saving
        app.Store.ReturnBatch(failed);
        Assert.True(app.Store.HasPendingChanges);

        var retry = app.Store.TakeDirty();
        Assert.Equal(failed.Puts.Select(p => (p.Kind, p.Id)).OrderBy(x => x.Item1), retry.Puts.Select(p => (p.Kind, p.Id)).OrderBy(x => x.Item1));
        Assert.Contains("\"title\":\"B\"", retry.Puts.Single(p => p.Kind == EntityKind.Card).Json); // latest state, not the stale JSON
        Assert.Equal([ActivityAction.CardCreated, ActivityAction.TitleChanged], retry.Activity.Select(a => a.Action)); // original order kept
    }

    [Fact]
    public void ReturnBatch_OfAPutForAnEntityDeletedSince_BecomesADelete()
    {
        var app = Clean();
        var card = app.AddCard("To Do", "A");
        var failed = app.Store.TakeDirty();
        app.Cards.Delete(app.Card(card.Id));
        app.Store.ReturnBatch(failed);
        var retry = app.Store.TakeDirty();
        Assert.Contains((EntityKind.Card, card.Id), retry.Deletes);
        Assert.DoesNotContain(retry.Puts, p => p.Id == card.Id);
    }

    [Fact]
    public void ReturnBatch_KeepsSettingsFlag()
    {
        var app = Clean();
        app.Store.UpdateSettings(s => s.UndoDepth = 10);
        var failed = app.Store.TakeDirty();
        Assert.True(failed.SettingsChanged);
        app.Store.ReturnBatch(failed);
        Assert.True(app.Store.TakeDirty().SettingsChanged);
    }

    [Fact]
    public void NoOpMutation_ProducesNoDirtyRecordsNoUndoAndNoEvents()
    {
        var app = Clean();
        var card = app.AddCard("To Do", "A");
        app.Store.TakeDirty();
        var changed = 0;
        var dirtied = 0;
        app.Store.Changed += () => changed++;
        app.Store.Dirtied += () => dirtied++;
        var undoLabel = app.Store.UndoLabel;

        app.Store.Mutate("Nothing", scope => scope.Touch(app.Card(card.Id)));
        app.Cards.Rename(app.Card(card.Id), "A");
        app.Cards.SetPriority(app.Card(card.Id), Priority.None);
        app.Boards.Update(app.CurrentBoard(), _ => { });

        Assert.Equal(0, changed);
        Assert.Equal(0, dirtied);
        Assert.Equal(undoLabel, app.Store.UndoLabel);
        Assert.True(app.Store.TakeDirty().IsEmpty);
    }

    [Fact]
    public void AddThenRemoveInSameScope_LeavesNoTrace()
    {
        var app = Clean();
        var undoLabel = app.Store.UndoLabel;
        app.Store.Mutate("Add and remove", scope =>
        {
            var w = scope.Add(new Workspace { Name = "Temp" });
            scope.Remove(w);
        });
        Assert.True(app.Store.TakeDirty().IsEmpty);
        Assert.Equal(undoLabel, app.Store.UndoLabel);
        Assert.Single(app.Store.Workspaces);
    }

    [Fact]
    public void ExceptionInsideMutate_RollsBackEverything()
    {
        var app = Clean();
        var card = app.AddCard("To Do", "A");
        app.Store.TakeDirty();
        var state = Qa.State(app.Store);
        var undoLabel = app.Store.UndoLabel;
        Assert.Throws<InvalidOperationException>(() => app.Store.Mutate("Boom", scope =>
        {
            scope.Touch(app.Card(card.Id)).Title = "Changed";
            CardOps.Create(scope, app.List("Review"), "Should vanish");
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal(state, Qa.State(app.Store));
        Assert.Equal(undoLabel, app.Store.UndoLabel);
        Assert.True(app.Store.TakeDirty().IsEmpty);
        Assert.Equal(["A"], app.TitlesIn("To Do"));
        Assert.Empty(app.TitlesIn("Review"));
    }

    [Fact]
    public void Commit_StampsUpdatedAtOnlyOnChangedEntities()
    {
        var app = new TestApp();
        var a = app.AddCard("To Do", "A");
        var b = app.AddCard("To Do", "B");
        var created = app.Card(b.Id).UpdatedAt;
        app.Clock.Advance(TimeSpan.FromHours(1));
        app.Cards.Rename(app.Card(a.Id), "A2");
        Assert.Equal(app.Clock.Now, app.Card(a.Id).UpdatedAt);
        Assert.Equal(created, app.Card(b.Id).UpdatedAt);
        Assert.NotEqual(app.Clock.Now, app.Card(a.Id).CreatedAt);
    }

    [Fact]
    public void Events_AreRaisedOncePerCommittedChange()
    {
        var app = Clean();
        var changed = 0;
        var dirtied = 0;
        app.Store.Changed += () => changed++;
        app.Store.Dirtied += () => dirtied++;
        var revision = app.Store.Revision;
        var card = app.AddCard("To Do", "A");
        app.Cards.Move(card, app.List("Done").Id, 0); // includes automation, still one change
        Assert.Equal(2, changed);
        Assert.Equal(2, dirtied);
        Assert.Equal(revision + 2, app.Store.Revision);
    }

    [Fact]
    public void ReplaceAll_MarksMissingForDeleteAndNewForPut()
    {
        var app = new TestApp();
        var oldCard = app.AddCard("To Do", "Old");
        app.Store.TakeDirty();
        var snapshot = new StoreSnapshot
        {
            Workspaces = [new Workspace { Id = "w1", Name = "Restored" }],
            Boards = [new Board { Id = "b1", WorkspaceId = "w1", Name = "Restored board" }],
            Lists = [new BoardList { Id = "l1", BoardId = "b1", Name = "Only" }],
            Cards = [new TaskCard { Id = "c1", BoardId = "b1", ListId = "l1", Title = "Restored card" }],
            Activity = [new ActivityEntry { BoardId = "b1", Action = ActivityAction.BoardCreated }],
            Settings = new AppSettings { UndoDepth = 7 },
        };

        app.Store.ReplaceAll(snapshot);

        Assert.True(app.Store.ReplacedAll);
        Assert.False(app.Store.CanUndo);
        Assert.Null(app.Store.FindCard(oldCard.Id));
        Assert.Equal(7, app.Store.Settings.UndoDepth);
        var batch = app.Store.TakeDirty();
        Assert.Contains((EntityKind.Card, oldCard.Id), batch.Deletes);
        Assert.Contains((EntityKind.Board, app.Board.Id), batch.Deletes);
        Assert.Contains((EntityKind.Workspace, app.Workspace.Id), batch.Deletes);
        Assert.Equal(["b1", "c1", "l1", "w1"], batch.Puts.Select(p => p.Id).Order(StringComparer.Ordinal));
        Assert.Single(batch.Activity);
        Assert.True(batch.SettingsChanged);
        Assert.Equal(["Restored card"], app.Store.CardsIn("l1").Select(c => c.Title));
    }

    [Fact]
    public void Load_ReplacesStateWithoutDirtyingAndClearsHistory()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        var snapshot = ProjectJsonRoundTrip(app.Store.ToSnapshot());
        var fresh = new ProjectStore(app.Clock);
        fresh.Load(snapshot);
        Assert.False(fresh.CanUndo);
        Assert.False(fresh.HasPendingChanges);
        Assert.Equal(Qa.State(app.Store), Qa.State(fresh));
        Assert.Equal(app.Store.ActivityOf(app.Board.Id).Count, fresh.ActivityOf(app.Board.Id).Count);
    }

    private static StoreSnapshot ProjectJsonRoundTrip(StoreSnapshot snapshot)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(snapshot, ProjectJson.Context.StoreSnapshot);
        return System.Text.Json.JsonSerializer.Deserialize(json, ProjectJson.Context.StoreSnapshot)!;
    }
}
