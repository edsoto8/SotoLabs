using System.Diagnostics;
using System.Text.Json;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;
using Xunit.Abstractions;

namespace SotoLabs.Projects.Tests;

public class PerformanceTests(ITestOutputHelper output)
{
    private readonly Dictionary<string, double> timings = [];

    private T Time<T>(string name, Func<T> action)
    {
        var sw = Stopwatch.StartNew();
        var result = action();
        sw.Stop();
        timings[name] = sw.Elapsed.TotalMilliseconds;
        output.WriteLine($"{name,-55} {sw.Elapsed.TotalMilliseconds,10:F1} ms");
        return result;
    }

    private void Time(string name, Action action) => Time<object?>(name, () => { action(); return null; });

    [Fact]
    public void LargeDataSet_OperationsStayFast()
    {
        var clock = new FakeClock();
        var store = new ProjectStore(clock) { Automation = new AutomationEngine() };
        var workspaces = new WorkspaceService(store);
        var boards = new BoardService(store);
        var lists = new ListService(store);
        var cards = new CardService(store);
        var total = Stopwatch.StartNew();

        // ---------------------------------------------------------------- build
        var wsList = Time("Create 20 workspaces", () => Enumerable.Range(0, 20).Select(i => workspaces.Create("Workspace " + i)).ToList());
        var boardList = Time("Create 100 boards (5 lists each)", () =>
            Enumerable.Range(0, 100).Select(i => boards.Create(wsList[i % 20].Id, "Board " + i)).ToList());
        var big = boardList[0];
        Time("Add 25 lists to the big board (one step)", () => store.Mutate("bulk lists", scope =>
        {
            for (var i = 0; i < 25; i++) ListService.CreateIn(scope, big.Id, "Extra list " + i);
        }));
        var bigLists = store.ActiveListsOf(big.Id);
        Assert.Equal(30, bigLists.Count);
        var labelIds = store.FindBoard(big.Id)!.Labels.Select(l => l.Id).ToList();

        Time("Bulk create 1,000 cards x 2 checklists x 5 items + ~19k activity (one step)", () => store.Mutate("bulk cards", scope =>
        {
            for (var i = 0; i < 1000; i++)
            {
                var card = CardOps.Create(scope, bigLists[i % 30], $"Card {i} widget");
                card.Description = $"Description of card {i}. Mentions {(i % 10 == 0 ? "zebra" : "horse")}.";
                card.Priority = (Priority)(i % 5);
                card.LabelIds = [labelIds[i % labelIds.Count]];
                card.DueDate = new DateOnly(2026, 3, 1).AddDays(i % 40);
                card.Checklists =
                [
                    new Checklist { Title = "A", Items = Enumerable.Range(0, 5).Select(j => new ChecklistItem { Text = $"Step {j} of {i}", IsComplete = j < 2 }).ToList() },
                    new Checklist { Title = "B", Items = Enumerable.Range(0, 5).Select(j => new ChecklistItem { Text = $"Check {j}" }).ToList() },
                ];
                for (var j = 0; j < 19; j++) scope.Log(big.Id, card.Id, ActivityAction.CommentAdded, card.Title, null, "note " + j);
            }
        }));
        Assert.Equal(1000, store.CardsOf(big.Id).Count);
        var activityCount = store.ActivityOf(big.Id).Count;
        output.WriteLine($"Activity entries on the big board: {activityCount}");
        Assert.True(activityCount >= 20_000);

        // ---------------------------------------------------------------- operations
        var source = bigLists[0];
        var target = bigLists[1];
        var toMove = store.ActiveCardsIn(source.Id).Take(34).Concat(store.ActiveCardsIn(bigLists[2].Id).Take(33)).Concat(store.ActiveCardsIn(bigLists[3].Id).Take(33)).Select(c => c.Id).ToList();
        Assert.Equal(100, toMove.Count);
        var targetCount = store.ActiveCardsIn(target.Id).Count;
        store.UpdateSettings(s => s.UndoDepth = 150); // default depth (50) would drop half of the 100 moves
        store.TakeDirty();
        var beforeMoves = Qa.State(store);
        Time("Move 100 cards (100 undo steps)", () =>
        {
            foreach (var id in toMove) cards.Move(store.FindCard(id)!, target.Id, int.MaxValue); // append
        });
        Assert.Equal(targetCount + 100, store.ActiveCardsIn(target.Id).Count);
        Assert.Equal(100, store.TakeDirty().Puts.Count); // each move writes only the moved card (no renumbering here)
        var afterMoves = Qa.State(store);

        var filter = new CardFilter
        {
            Keyword = "widget",
            LabelIds = [labelIds[0], labelIds[1], labelIds[2]],
            Due = [DueFilter.Overdue, DueFilter.DueThisWeek],
            Completion = CompletionFilter.Incomplete,
        };
        var bigBoard = store.FindBoard(big.Id)!;
        var filtered = Time("Filter 1,000 cards (x10)", () =>
        {
            IReadOnlyList<TaskCard> r = [];
            for (var i = 0; i < 10; i++) r = filter.Apply(store, bigBoard);
            return r;
        });
        Assert.NotEmpty(filtered);

        var found = Time("Global search 'zebra' (x10)", () =>
        {
            IReadOnlyList<SearchResult> r = [];
            for (var i = 0; i < 10; i++) r = SearchService.Search(store, "zebra", limit: 1000);
            return r;
        });
        Assert.Equal(100, found.Count);
        var checklistHits = Time("Global search 'step 3 of 999' (checklist text)", () => SearchService.Search(store, "Step 3 of 999"));
        Assert.Contains(checklistHits, r => r.Title == "Card 999 widget");

        Time("Undo 100 moves", () => { for (var i = 0; i < 100; i++) Assert.True(store.Undo()); });
        Assert.Equal(beforeMoves, Qa.State(store));
        Time("Redo 100 moves", () => { for (var i = 0; i < 100; i++) Assert.True(store.Redo()); });
        Assert.Equal(afterMoves, Qa.State(store));

        store.TakeDirty();
        var edited = store.CardsOf(big.Id)[500];
        Time("Edit one card title", () => cards.Rename(store.FindCard(edited.Id)!, "Edited title"));
        var batch = Time("TakeDirty after one card edit", () => store.TakeDirty());
        Assert.Single(batch.Puts);
        Assert.Equal((EntityKind.Card, edited.Id), (batch.Puts[0].Kind, batch.Puts[0].Id));
        Assert.Empty(batch.Deletes);
        Assert.Single(batch.Activity);

        var json = Time("Full snapshot serialization", () => JsonSerializer.Serialize(store.ToSnapshot(), ProjectJson.Context.StoreSnapshot));
        output.WriteLine($"Snapshot size: {json.Length / 1024.0 / 1024.0:F2} MB, {store.Cards.Count} cards, {store.Lists.Count} lists, {store.Boards.Count} boards");
        var restored = Time("Full snapshot deserialize + Load", () =>
        {
            var s = new ProjectStore(clock);
            s.Load(JsonSerializer.Deserialize(json, ProjectJson.Context.StoreSnapshot)!);
            return s;
        });
        Assert.Equal(store.Cards.Count, restored.Cards.Count);

        total.Stop();
        output.WriteLine($"{"TOTAL",-55} {total.Elapsed.TotalMilliseconds,10:F1} ms");

        // Generous limits: these catch accidental O(n^2) regressions, not machine speed.
        Assert.True(timings["Create 100 boards (5 lists each)"] < 5_000);
        Assert.True(timings["Bulk create 1,000 cards x 2 checklists x 5 items + ~19k activity (one step)"] < 10_000);
        Assert.True(timings["Move 100 cards (100 undo steps)"] < 5_000);
        Assert.True(timings["Filter 1,000 cards (x10)"] < 2_000);
        Assert.True(timings["Global search 'zebra' (x10)"] < 3_000);
        Assert.True(timings["Undo 100 moves"] < 3_000);
        Assert.True(timings["Redo 100 moves"] < 3_000);
        Assert.True(timings["TakeDirty after one card edit"] < 100);
        Assert.True(timings["Full snapshot serialization"] < 5_000);
        Assert.True(total.Elapsed.TotalSeconds < 30);
    }
}
