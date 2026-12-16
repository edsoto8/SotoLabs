using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class CardTests
{
    private static TestApp WithFour(out TaskCard[] cards)
    {
        var app = new TestApp();
        cards = new[] { "A", "B", "C", "D" }.Select(t => app.AddCard("To Do", t)).ToArray();
        return app;
    }

    [Fact]
    public void Create_NumbersCardsSequentiallyPerBoard()
    {
        var app = new TestApp();
        var a = app.AddCard("To Do", "A");
        var b = app.AddCard("Backlog", "B");
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        var c = app.Cards.Create(app.Store.ListsOf(other.Id)[0].Id, "C");
        Assert.Equal(1, a.Number);
        Assert.Equal(2, b.Number);
        Assert.Equal(1, c.Number);
        Assert.Equal(3, app.CurrentBoard().NextCardNumber);
        Assert.Equal(app.Board.Id, a.BoardId);
        Assert.Equal(app.List("To Do").Id, a.ListId);
    }

    [Fact]
    public void Create_NumbersAreNotReusedAfterDelete()
    {
        var app = new TestApp();
        var a = app.AddCard("To Do", "A");
        app.Cards.Delete(a);
        Assert.Equal(2, app.AddCard("To Do", "B").Number);
    }

    [Fact]
    public void Create_AtIndex_AndTrimsTitle()
    {
        var app = WithFour(out _);
        var x = app.AddCard("To Do", "  X  ", 1);
        Assert.Equal("X", x.Title);
        Assert.Equal(["A", "X", "B", "C", "D"], app.TitlesIn("To Do"));
        app.AddCard("To Do", "First", 0);
        Assert.Equal("First", app.TitlesIn("To Do")[0]);
    }

    [Fact]
    public void Create_Invalid_Throws()
    {
        var app = new TestApp();
        Assert.Throws<ArgumentException>(() => app.Cards.Create(app.List("To Do").Id, "  "));
        Assert.Throws<ArgumentException>(() => app.Cards.Create("missing", "x"));
    }

    [Fact]
    public void Rename_And_SetDescription()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.Rename(card, " Renamed ");
        app.Cards.SetDescription(app.Card(card.Id), "Some **text**");
        Assert.Equal("Renamed", app.Card(card.Id).Title);
        Assert.Equal("Some **text**", app.Card(card.Id).Description);
    }

    [Fact]
    public void Edit_ToBlankTitle_KeepsOldTitle()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.Edit(card, c => c.Title = "   ");
        Assert.Equal("A", app.Card(card.Id).Title);
    }

    [Theory]
    [InlineData("A", 0, new[] { "A", "B", "C", "D" })]
    [InlineData("A", 1, new[] { "B", "A", "C", "D" })]
    [InlineData("A", 2, new[] { "B", "C", "A", "D" })]
    [InlineData("A", 3, new[] { "B", "C", "D", "A" })]
    [InlineData("D", 0, new[] { "D", "A", "B", "C" })]
    [InlineData("D", 1, new[] { "A", "D", "B", "C" })]
    [InlineData("D", 2, new[] { "A", "B", "D", "C" })]
    [InlineData("C", 1, new[] { "A", "C", "B", "D" })]
    [InlineData("B", 99, new[] { "A", "C", "D", "B" })]
    [InlineData("C", -5, new[] { "C", "A", "B", "D" })]
    public void Move_WithinList_PlacesCardAtIndex(string title, int index, string[] expected)
    {
        var app = WithFour(out var cards);
        var card = cards.Single(c => c.Title == title);
        app.Cards.Move(card, card.ListId, index);
        Assert.Equal(expected, app.TitlesIn("To Do"));
        Assert.Equal(Math.Clamp(index, 0, 3), app.Cards.IndexOf(app.Card(card.Id)));
        Assert.DoesNotContain(app.ActivityOf(card), a => a.Action == ActivityAction.CardMoved);
    }

    [Theory]
    [InlineData(0, new[] { "B", "X", "Y" })]
    [InlineData(1, new[] { "X", "B", "Y" })]
    [InlineData(2, new[] { "X", "Y", "B" })]
    public void Move_ToAnotherList_PlacesCardAtIndex(int index, string[] expected)
    {
        var app = WithFour(out var cards);
        app.AddCard("Review", "X");
        app.AddCard("Review", "Y");
        app.Cards.Move(cards[1], app.List("Review").Id, index);
        Assert.Equal(expected, app.TitlesIn("Review"));
        Assert.Equal(["A", "C", "D"], app.TitlesIn("To Do"));
        var moved = Assert.Single(app.ActivityOf(cards[1]), a => a.Action == ActivityAction.CardMoved);
        Assert.Equal("To Do", moved.OldValue);
        Assert.Equal("Review", moved.NewValue);
    }

    [Fact]
    public void Move_ToSameIndex_IsANoOp()
    {
        var app = WithFour(out var cards);
        app.AddCard("To Do", "X", 1); // uneven spacing: A, X, B, C, D
        var state = Qa.State(app.Store);
        var undoLabel = app.Store.UndoLabel;
        app.Store.TakeDirty();
        app.Cards.Move(cards[1], cards[1].ListId, 2); // B is already at index 2
        Assert.Equal(["A", "X", "B", "C", "D"], app.TitlesIn("To Do"));
        Assert.Equal(state, Qa.State(app.Store));
        Assert.Equal(undoLabel, app.Store.UndoLabel);
        Assert.True(app.Store.TakeDirty().IsEmpty);
    }

    [Fact]
    public void Move_ToAnotherBoard_MapsLabelsAndRenumbers()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        app.Cards.Create(app.Store.ListsOf(other.Id)[0].Id, "Existing");
        var field = app.Boards.AddField(app.CurrentBoard(), "Sprint", CustomFieldType.Text);
        app.Boards.AddField(app.Store.FindBoard(other.Id)!, "sprint", CustomFieldType.Text);
        var card = app.AddCard("To Do", "Traveler");
        app.Cards.ToggleLabel(card, app.LabelId("Feature"));
        app.Cards.SetCustomField(app.Card(card.Id), field.Id, "S1");
        var target = app.Store.ListsOf(other.Id)[1];

        app.Cards.Move(app.Card(card.Id), target.Id, 0);

        var moved = app.Card(card.Id);
        var otherBoard = app.Store.FindBoard(other.Id)!;
        Assert.Equal(other.Id, moved.BoardId);
        Assert.Equal(target.Id, moved.ListId);
        Assert.Equal(2, moved.Number);
        Assert.Equal(otherBoard.Labels.Single(l => l.Name == "Feature").Id, Assert.Single(moved.LabelIds));
        var otherField = otherBoard.CustomFields.Single();
        Assert.Equal("S1", moved.CustomFieldValues[otherField.Id]);
        Assert.Single(moved.CustomFieldValues);
        Assert.Empty(app.TitlesIn("To Do"));
        Assert.Contains(app.Store.ActivityOf(other.Id), a => a.CardId == card.Id && a.Action == ActivityAction.CardMoved);
    }

    [Fact]
    public void Move_ToAnotherBoardsDoneList_RunsTargetBoardRules()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        var card = app.AddCard("To Do", "Traveler");
        app.Cards.Move(card, app.Store.ListsOf(other.Id)[^1].Id, 0);
        Assert.True(app.Card(card.Id).IsComplete);
    }

    [Fact]
    public void Duplicate_PlacesCopyAfterSource_WithNewNumberAndNoComments()
    {
        var app = WithFour(out var cards);
        app.Cards.AddComment(cards[1], "note");
        var cl = app.Cards.AddChecklist(app.Card(cards[1].Id), "CL");
        app.Cards.AddItem(app.Card(cards[1].Id), cl.Id, "item");
        app.Cards.AddLink(app.Card(cards[1].Id), "https://example.com", null);

        var copy = app.Cards.Duplicate(app.Card(cards[1].Id));

        Assert.Equal("B (copy)", copy.Title);
        Assert.Equal(["A", "B", "B (copy)", "C", "D"], app.TitlesIn("To Do"));
        Assert.Equal(5, copy.Number);
        Assert.Empty(copy.Comments);
        var source = app.Card(cards[1].Id);
        Assert.NotEqual(source.Checklists[0].Id, copy.Checklists[0].Id);
        Assert.NotEqual(source.Checklists[0].Items[0].Id, copy.Checklists[0].Items[0].Id);
        Assert.NotEqual(source.Attachments[0].Id, copy.Attachments[0].Id);
        Assert.Equal("item", copy.Checklists[0].Items[0].Text);
    }

    [Fact]
    public void CopyTo_AnotherList()
    {
        var app = WithFour(out var cards);
        var copy = app.Cards.CopyTo(cards[0], app.List("Review").Id, 0);
        Assert.Equal("A", copy.Title);
        Assert.Equal(["A"], app.TitlesIn("Review"));
        Assert.Equal(4, app.TitlesIn("To Do").Count);
    }

    [Fact]
    public void Archive_ThenRestore_ReturnsToOriginalList()
    {
        var app = WithFour(out var cards);
        app.Cards.Archive(cards[1]);
        Assert.Equal(["A", "C", "D"], app.TitlesIn("To Do"));
        Assert.True(app.Card(cards[1].Id).IsArchived);
        Assert.Equal(app.Clock.Now, app.Card(cards[1].Id).ArchivedAt);
        app.Cards.Restore(app.Card(cards[1].Id));
        Assert.Equal(["A", "B", "C", "D"], app.TitlesIn("To Do"));
        Assert.Null(app.Card(cards[1].Id).ArchivedAt);
        var actions = app.ActivityOf(cards[1]).Select(a => a.Action).ToList();
        Assert.Contains(ActivityAction.CardArchived, actions);
        Assert.Contains(ActivityAction.CardRestored, actions);
    }

    [Fact]
    public void Restore_WhenOriginalListArchived_FallsBackToFirstActiveList()
    {
        var app = new TestApp();
        var card = app.AddCard("Review", "R");
        app.Cards.Archive(card);
        app.Lists.Archive(app.List("Review"));
        app.Cards.Restore(app.Card(card.Id));
        var restored = app.Card(card.Id);
        Assert.False(restored.IsArchived);
        Assert.Equal(app.List("Backlog").Id, restored.ListId);
        Assert.Contains("R", app.TitlesIn("Backlog"));
    }

    [Fact]
    public void Restore_WhenOriginalListDeleted_FallsBackToFirstActiveList()
    {
        var app = new TestApp();
        var card = app.AddCard("Review", "R");
        app.Cards.Archive(card);
        // ListService.Delete removes the cards too, so remove only the list (as an import could leave it).
        app.Store.Mutate("Remove list only", scope => scope.Remove(app.List("Review")));
        app.Lists.Archive(app.List("Backlog"));
        app.Cards.Restore(app.Card(card.Id));
        Assert.Equal(app.List("To Do").Id, app.Card(card.Id).ListId); // first non-archived list
    }

    [Fact]
    public void Delete_RemovesCard()
    {
        var app = WithFour(out var cards);
        app.Cards.Delete(cards[0]);
        Assert.Null(app.Store.FindCard(cards[0].Id));
        Assert.Equal(["B", "C", "D"], app.TitlesIn("To Do"));
    }

    [Fact]
    public void SetComplete_SetsAndClearsCompletedAt()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Clock.Advance(TimeSpan.FromMinutes(5));
        app.Cards.SetComplete(card, true);
        Assert.True(app.Card(card.Id).IsComplete);
        Assert.Equal(app.Clock.Now, app.Card(card.Id).CompletedAt);
        app.Cards.SetComplete(app.Card(card.Id), false);
        Assert.False(app.Card(card.Id).IsComplete);
        Assert.Null(app.Card(card.Id).CompletedAt);
        var actions = app.ActivityOf(card).Select(a => a.Action).ToList();
        Assert.Contains(ActivityAction.CardCompleted, actions);
        Assert.Contains(ActivityAction.CardReopened, actions);
    }

    [Fact]
    public void ToggleLabel_AddsThenRemoves_WithActivity()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        var bug = app.LabelId("Bug");
        app.Cards.ToggleLabel(card, bug);
        Assert.Equal([bug], app.Card(card.Id).LabelIds);
        app.Cards.ToggleLabel(app.Card(card.Id), bug);
        Assert.Empty(app.Card(card.Id).LabelIds);
        var log = app.ActivityOf(card);
        Assert.Contains(log, a => a.Action == ActivityAction.LabelAdded && a.NewValue == "Bug");
        Assert.Contains(log, a => a.Action == ActivityAction.LabelRemoved && a.OldValue == "Bug");
    }

    [Fact]
    public void SetCover_ValidatesPalette()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.SetCover(card, "red");
        Assert.Equal("red", app.Card(card.Id).CoverColor);
        app.Cards.SetCover(app.Card(card.Id), "bogus");
        Assert.Equal("blue", app.Card(card.Id).CoverColor);
        app.Cards.SetCover(app.Card(card.Id), null);
        Assert.Null(app.Card(card.Id).CoverColor);
    }

    [Fact]
    public void Comments_AddEditDelete()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        Assert.Null(app.Cards.AddComment(card, "   "));
        var comment = app.Cards.AddComment(card, "  First  ")!;
        Assert.Equal("First", comment.Text);
        Assert.Equal(app.Clock.Now, comment.CreatedAt);
        Assert.Contains(app.ActivityOf(card), a => a.Action == ActivityAction.CommentAdded && a.NewValue == "First");

        app.Clock.Advance(TimeSpan.FromMinutes(1));
        app.Cards.EditComment(app.Card(card.Id), comment.Id, "Edited");
        var edited = app.Card(card.Id).Comments.Single();
        Assert.Equal("Edited", edited.Text);
        Assert.Equal(app.Clock.Now, edited.EditedAt);

        app.Cards.DeleteComment(app.Card(card.Id), comment.Id);
        Assert.Empty(app.Card(card.Id).Comments);
    }

    [Fact]
    public void AddComment_LongText_IsShortenedInActivity()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.AddComment(card, new string('x', 500));
        var entry = app.ActivityOf(card).Single(a => a.Action == ActivityAction.CommentAdded);
        Assert.Equal(121, entry.NewValue!.Length);
        Assert.Equal(500, app.Card(card.Id).Comments[0].Text.Length);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(document.cookie)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///etc/passwd")]
    [InlineData("")]
    public void AddLink_RejectsUnsafeUrls(string url)
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        Assert.Throws<ArgumentException>(() => app.Cards.AddLink(card, url, null));
        Assert.Empty(app.Card(card.Id).Attachments);
    }

    [Fact]
    public void AddLink_NormalizesAndNamesGitHubLinks_RemoveAttachment()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        var link = app.Cards.AddLink(card, "github.com/acme/rocket/pull/42", null);
        Assert.Equal(AttachmentKind.Link, link.Kind);
        Assert.Equal("https://github.com/acme/rocket/pull/42", link.Url);
        Assert.Equal("acme/rocket#42", link.Name);
        Assert.Equal(app.Clock.Now, link.AddedAt);
        var named = app.Cards.AddLink(app.Card(card.Id), "https://example.com/x", "  Spec  ");
        Assert.Equal("Spec", named.Name);
        Assert.Contains(app.ActivityOf(card), a => a.Action == ActivityAction.AttachmentAdded && a.NewValue == "acme/rocket#42");

        app.Cards.RemoveAttachment(app.Card(card.Id), link.Id);
        Assert.Equal(["Spec"], app.Card(card.Id).Attachments.Select(a => a.Name));
        Assert.Contains(app.ActivityOf(card), a => a.Action == ActivityAction.AttachmentRemoved && a.OldValue == "acme/rocket#42");
    }

    [Fact]
    public void Activity_IsRecordedForEachMeaningfulChange()
    {
        var app = new TestApp();
        var field = app.Boards.AddField(app.CurrentBoard(), "Points", CustomFieldType.Number);
        var card = app.AddCard("To Do", "Card");
        var created = Assert.Single(app.ActivityOf(card));
        Assert.Equal(ActivityAction.CardCreated, created.Action);
        Assert.Equal("To Do", created.NewValue);
        Assert.Equal(app.Clock.Now, created.Timestamp);

        app.Cards.Rename(app.Card(card.Id), "Card 2");
        app.Cards.SetDescription(app.Card(card.Id), "desc");
        app.Cards.SetPriority(app.Card(card.Id), Priority.High);
        app.Cards.SetDates(app.Card(card.Id), new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 12), new TimeOnly(14, 30));
        app.Cards.SetCustomField(app.Card(card.Id), field.Id, "5");
        app.Cards.Move(app.Card(card.Id), app.List("Review").Id, 0);

        var log = app.ActivityOf(card);
        var title = log.Single(a => a.Action == ActivityAction.TitleChanged);
        Assert.Equal(("Card", "Card 2"), (title.OldValue, title.NewValue));
        Assert.Equal(("", "desc"), (log.Single(a => a.Action == ActivityAction.DescriptionChanged).OldValue, log.Single(a => a.Action == ActivityAction.DescriptionChanged).NewValue));
        var priority = log.Single(a => a.Action == ActivityAction.PriorityChanged);
        Assert.Equal(("None", "High"), (priority.OldValue, priority.NewValue));
        var dates = log.Single(a => a.Action == ActivityAction.DatesChanged);
        Assert.Null(dates.OldValue);
        Assert.Equal("Start 2026-03-01, Due 2026-03-12 14:30", dates.NewValue);
        var custom = log.Single(a => a.Action == ActivityAction.CustomFieldChanged);
        Assert.Equal(("Points", null, "5"), (custom.Entity, custom.OldValue, custom.NewValue));
        var moved = log.Single(a => a.Action == ActivityAction.CardMoved);
        Assert.Equal(("To Do", "Review"), (moved.OldValue, moved.NewValue));
    }

    [Fact]
    public void NoOpEdits_RecordNoActivity()
    {
        var app = new TestApp();
        var field = app.Boards.AddField(app.CurrentBoard(), "Points", CustomFieldType.Number);
        var card = app.AddCard("To Do", "Card");
        app.Cards.SetPriority(app.Card(card.Id), Priority.Low);
        app.Cards.SetDates(app.Card(card.Id), null, new DateOnly(2026, 3, 12), null);
        app.Cards.SetCustomField(app.Card(card.Id), field.Id, "3");
        var comment = app.Cards.AddComment(app.Card(card.Id), "hi")!;
        var activityCount = app.Store.ActivityOf(app.Board.Id).Count;

        var c = app.Card(card.Id);
        app.Cards.Rename(c, "Card");
        app.Cards.Rename(c, " Card ");
        app.Cards.SetDescription(c, "");
        app.Cards.SetPriority(c, Priority.Low);
        app.Cards.SetDates(c, null, new DateOnly(2026, 3, 12), null);
        app.Cards.SetCustomField(c, field.Id, "3");
        app.Cards.SetCustomField(c, "unknown-field", null);
        app.Cards.Edit(c, x => x.Title = x.Title);
        app.Cards.SetComplete(c, false);
        app.Cards.EditComment(c, comment.Id, "hi");
        app.Cards.DeleteComment(c, "no-such-comment");
        app.Cards.RemoveAttachment(c, "no-such-attachment");
        app.Cards.Move(c, c.ListId, 0);
        app.Cards.Restore(c); // not archived

        Assert.Equal(activityCount, app.Store.ActivityOf(app.Board.Id).Count);
    }

    [Fact]
    public void NoOpEdits_ProduceNoDirtyRecordsNoUndoAndNoRevision()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Card");
        app.Cards.SetPriority(app.Card(card.Id), Priority.Low);
        app.Store.TakeDirty();
        var undoLabel = app.Store.UndoLabel;
        var revision = app.Store.Revision;
        var state = Qa.State(app.Store);
        var c = app.Card(card.Id);

        app.Cards.Rename(c, "Card");
        app.Cards.SetDescription(c, "");
        app.Cards.SetPriority(c, Priority.Low);
        app.Cards.SetDates(c, null, null, null);
        app.Cards.Edit(c, x => x.Title = x.Title);
        app.Cards.SetComplete(c, false);
        app.Cards.DeleteComment(c, "nope");
        app.Cards.DeleteChecklist(c, "nope");
        app.Cards.RemoveAttachment(c, "nope");
        app.Cards.Move(c, c.ListId, 0);
        app.Boards.DeleteRule(app.CurrentBoard(), "nope");
        app.Lists.SetWipLimit(app.List("To Do"), null);

        Assert.Equal(state, Qa.State(app.Store));
        Assert.Equal(undoLabel, app.Store.UndoLabel);
        Assert.Equal(revision, app.Store.Revision);
        Assert.False(app.Store.HasPendingChanges);
        Assert.True(app.Store.TakeDirty().IsEmpty);
    }
}
