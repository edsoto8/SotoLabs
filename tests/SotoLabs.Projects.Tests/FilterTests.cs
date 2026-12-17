using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class FilterTests
{
    /// <summary>
    /// Today is Tue 2026-03-10 09:00. Cards (board order):
    /// To Do: A (Bug, High, due yesterday, attachment), B (Feature, due today, incomplete checklist),
    ///        C (Bug+Feature, Low, due Sun 03-15, complete), D (no labels, due Mon 03-16, Points=8)
    /// Review: E (Research, Critical, no due, created 10 days earlier, complete checklist)
    /// </summary>
    private sealed class Fixture
    {
        public TestApp App { get; } = new();
        public string Bug, Feature, Research, Points;

        public Fixture()
        {
            var app = App;
            app.Clock.Now = app.Clock.Now.AddDays(-10);
            var e = app.AddCard("Review", "E research spike");
            var cl = app.Cards.AddChecklist(e, "CL");
            var item = app.Cards.AddItem(app.Card(e.Id), cl.Id, "only")!;
            app.Cards.ToggleItem(app.Card(e.Id), cl.Id, item.Id);
            app.Clock.Now = app.Clock.Now.AddDays(10);

            Bug = app.LabelId("Bug");
            Feature = app.LabelId("Feature");
            Research = app.LabelId("Research");
            Points = app.Boards.AddField(app.CurrentBoard(), "Points", CustomFieldType.Number).Id;
            app.Cards.ToggleLabel(app.Card(e.Id), Research);
            app.Cards.SetPriority(app.Card(e.Id), Priority.Critical);

            var a = app.AddCard("To Do", "A login crash");
            app.Cards.Edit(a, c => { c.LabelIds.Add(Bug); c.Priority = Priority.High; c.DueDate = new DateOnly(2026, 3, 9); });
            app.Cards.AddLink(app.Card(a.Id), "https://example.com/log", "log");

            var b = app.AddCard("To Do", "B signup form");
            app.Cards.Edit(b, c => { c.LabelIds.Add(Feature); c.DueDate = new DateOnly(2026, 3, 10); });
            var bcl = app.Cards.AddChecklist(app.Card(b.Id), "CL");
            app.Cards.AddItem(app.Card(b.Id), bcl.Id, "todo");

            var c = app.AddCard("To Do", "C crash report");
            app.Cards.Edit(c, x => { x.LabelIds.Add(Bug); x.LabelIds.Add(Feature); x.Priority = Priority.Low; x.DueDate = new DateOnly(2026, 3, 15); });
            app.Cards.SetComplete(app.Card(c.Id), true);

            var d = app.AddCard("To Do", "D docs");
            app.Cards.Edit(d, x => { x.DueDate = new DateOnly(2026, 3, 16); x.CustomFieldValues[Points] = "8"; });
        }

        public List<string> Run(CardFilter filter) =>
            filter.Apply(App.Store, App.CurrentBoard()).Select(c => c.Title[..1]).ToList();
    }

    [Fact]
    public void EmptyFilter_ShowsAllVisibleCardsInBoardOrder()
    {
        var f = new Fixture();
        var filter = new CardFilter();
        Assert.False(filter.IsActive);
        Assert.Equal(0, filter.ActiveCount);
        Assert.Equal(["A", "B", "C", "D", "E"], f.Run(filter));
    }

    [Fact]
    public void Keyword_MatchesSearchableText()
    {
        var f = new Fixture();
        Assert.Equal(["A", "C"], f.Run(new CardFilter { Keyword = "crash" }));
        Assert.Equal(["A"], f.Run(new CardFilter { Keyword = "crash login" }));
        Assert.Equal(["B"], f.Run(new CardFilter { Keyword = "todo" })); // checklist item
        Assert.Equal(["E"], f.Run(new CardFilter { Keyword = "research" }));
        Assert.Equal(["A", "B", "C", "D", "E"], f.Run(new CardFilter { Keyword = "   " }));
    }

    [Fact]
    public void Labels_AnyOrAll_AndNoLabels()
    {
        var f = new Fixture();
        Assert.Equal(["A", "B", "C"], f.Run(new CardFilter { LabelIds = [f.Bug, f.Feature] }));
        Assert.Equal(["C"], f.Run(new CardFilter { LabelIds = [f.Bug, f.Feature], MatchAllLabels = true }));
        Assert.Equal(["D"], f.Run(new CardFilter { NoLabels = true }));
        Assert.Equal(["A", "C", "D"], f.Run(new CardFilter { NoLabels = true, LabelIds = [f.Bug] }));
    }

    [Fact]
    public void Priorities()
    {
        var f = new Fixture();
        Assert.Equal(["A", "E"], f.Run(new CardFilter { Priorities = [Priority.High, Priority.Critical] }));
        Assert.Equal(["B", "D"], f.Run(new CardFilter { Priorities = [Priority.None] }));
    }

    [Theory]
    [InlineData(DueFilter.Overdue, new[] { "A" })]
    [InlineData(DueFilter.DueToday, new[] { "B" })]
    [InlineData(DueFilter.DueThisWeek, new[] { "A", "B", "C" })]
    [InlineData(DueFilter.DueNextWeek, new[] { "D" })]
    [InlineData(DueFilter.DueSoon, new[] { "B" })] // C is complete
    [InlineData(DueFilter.NoDueDate, new[] { "E" })]
    [InlineData(DueFilter.HasDueDate, new[] { "A", "B", "C", "D" })]
    public void Due_EachCriterion(DueFilter due, string[] expected)
    {
        var f = new Fixture();
        Assert.Equal(expected, f.Run(new CardFilter { Due = [due] }));
    }

    [Fact]
    public void Due_MultipleValuesAreOred()
    {
        var f = new Fixture();
        Assert.Equal(["A", "D", "E"], f.Run(new CardFilter { Due = [DueFilter.Overdue, DueFilter.DueNextWeek, DueFilter.NoDueDate] }));
    }

    [Fact]
    public void Completion()
    {
        var f = new Fixture();
        Assert.Equal(["C"], f.Run(new CardFilter { Completion = CompletionFilter.Complete }));
        Assert.Equal(["A", "B", "D", "E"], f.Run(new CardFilter { Completion = CompletionFilter.Incomplete }));
    }

    [Fact]
    public void Lists()
    {
        var f = new Fixture();
        Assert.Equal(["E"], f.Run(new CardFilter { ListIds = [f.App.List("Review").Id] }));
    }

    [Fact]
    public void CreatedAndUpdatedWithin()
    {
        var f = new Fixture();
        Assert.Equal(["A", "B", "C", "D"], f.Run(new CardFilter { CreatedWithinDays = 3 }));
        Assert.Equal(["A", "B", "C", "D", "E"], f.Run(new CardFilter { CreatedWithinDays = 10 }));
        f.App.Clock.Advance(TimeSpan.FromDays(5));
        f.App.Cards.Rename(f.App.Store.Cards.Values.Single(c => c.Title.StartsWith('D')), "D docs v2");
        Assert.Equal(["D"], f.Run(new CardFilter { UpdatedWithinDays = 1 }));
    }

    [Fact]
    public void AttachmentsChecklistAndFields()
    {
        var f = new Fixture();
        Assert.Equal(["A"], f.Run(new CardFilter { HasAttachments = true }));
        Assert.Equal(["B"], f.Run(new CardFilter { IncompleteChecklist = true }));
        Assert.Equal(["D"], f.Run(new CardFilter { Fields = [new FieldFilter(f.Points, ">=5")] }));
        Assert.Equal(["A", "B", "C", "D", "E"], f.Run(new CardFilter { Fields = [new FieldFilter("deleted-field", "x")] }));
    }

    [Fact]
    public void Combined_GroupsAreAnded()
    {
        var f = new Fixture();
        var filter = new CardFilter
        {
            LabelIds = [f.Bug],
            Completion = CompletionFilter.Incomplete,
            Due = [DueFilter.DueThisWeek],
            Keyword = "crash",
        };
        Assert.Equal(["A"], f.Run(filter));
        filter.Priorities = [Priority.Low];
        Assert.Empty(f.Run(filter));
    }

    [Fact]
    public void ArchivedCardsAndListsAreNotShown()
    {
        var f = new Fixture();
        f.App.Cards.Archive(f.App.Store.Cards.Values.Single(c => c.Title.StartsWith('A')));
        f.App.Lists.Archive(f.App.List("Review"));
        Assert.Equal(["B", "C", "D"], f.Run(new CardFilter()));
    }

    [Fact]
    public void Apply_DoesNotModifyCardsOrOrder()
    {
        var f = new Fixture();
        var state = Qa.State(f.App.Store);
        var revision = f.App.Store.Revision;
        var order = f.App.Store.VisibleCardsOf(f.App.Board.Id).Select(c => c.Id).ToList();
        var filter = new CardFilter { Keyword = "c", LabelIds = [f.Bug, f.Feature], Due = [DueFilter.HasDueDate], Completion = CompletionFilter.Any };
        var result = filter.Apply(f.App.Store, f.App.CurrentBoard());
        Assert.Equal(order.Where(result.Select(c => c.Id).Contains), result.Select(c => c.Id));
        Assert.Equal(state, Qa.State(f.App.Store));
        Assert.Equal(revision, f.App.Store.Revision);
        Assert.Equal(order, f.App.Store.VisibleCardsOf(f.App.Board.Id).Select(c => c.Id));
    }

    [Fact]
    public void ActiveCount_CountsEachSelectedValue_AndClearResets()
    {
        var filter = new CardFilter
        {
            Keyword = "x",
            LabelIds = ["l1", "l2"],
            NoLabels = true,
            Priorities = [Priority.High],
            Due = [DueFilter.Overdue, DueFilter.DueToday],
            Completion = CompletionFilter.Complete,
            ListIds = ["list"],
            CreatedWithinDays = 3,
            UpdatedWithinDays = 1,
            HasAttachments = true,
            IncompleteChecklist = true,
            Fields = [new FieldFilter("f", "1")],
            MatchAllLabels = true,
        };
        Assert.Equal(14, filter.ActiveCount);
        Assert.True(filter.IsActive);
        filter.Clear();
        Assert.Equal(0, filter.ActiveCount);
        Assert.False(filter.IsActive);
        Assert.False(filter.MatchAllLabels);
        Assert.Equal("", filter.Keyword);
        Assert.Equal(CompletionFilter.Any, filter.Completion);
    }
}
