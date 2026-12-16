using SotoLabs.Projects.Components.Board;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Pages;

namespace SotoLabs.Projects.ComponentTests;

public sealed class FilterPanelTests : ProjectsTestContext
{
    private readonly Board board;

    public FilterPanelTests()
    {
        (_, board) = CreateBoard();
        var todo = List(board, "To Do");
        var bug = Cards.Create(todo.Id, "Fix login crash");
        Cards.ToggleLabel(bug, Label(board, "Bug").Id);
        var feature = Cards.Create(todo.Id, "Dark mode");
        Cards.ToggleLabel(feature, Label(board, "Feature").Id);
        Cards.SetPriority(feature, Priority.High);
        Cards.Create(List(board, "Backlog").Id, "Write deploy guide");
    }

    private static List<string> VisibleTitles(IRenderedComponent<BoardPage> cut) =>
        cut.FindAll(".pm-lanes .pm-card-title-text").Select(t => t.TextContent).Order().ToList();

    private static AngleSharp.Dom.IElement LabelCheckbox(IRenderedComponent<FilterPanel> cut, string name) =>
        cut.FindAll(".pm-filter-panel label.pm-check").Single(l => l.QuerySelector(".pm-label")?.TextContent == name).QuerySelector("input")!;

    [Fact]
    public void Checking_a_label_adds_it_to_the_filter_and_notifies()
    {
        var filter = Ui.FilterFor(board.Id);
        var changes = 0;
        var cut = Render<FilterPanel>(p => p.Add(c => c.Board, board).Add(c => c.Filter, filter).Add(c => c.OnChanged, () => changes++));
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent == "Clear all");

        LabelCheckbox(cut, "Bug").Change(true);

        Assert.Equal([Label(board, "Bug").Id], filter.LabelIds);
        Assert.Equal(1, changes);
        Assert.Single(cut.FindAll("button"), b => b.TextContent == "Clear all");

        LabelCheckbox(cut, "Bug").Change(false);

        Assert.Empty(filter.LabelIds);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Match_all_labels_option_appears_only_with_two_labels_selected()
    {
        var filter = Ui.FilterFor(board.Id);
        var cut = Render<FilterPanel>(p => p.Add(c => c.Board, board).Add(c => c.Filter, filter));
        bool HasMatchAll() => cut.FindAll("label").Any(l => l.TextContent.Contains("Card must have all selected labels"));

        LabelCheckbox(cut, "Bug").Change(true);
        Assert.False(HasMatchAll());

        LabelCheckbox(cut, "Feature").Change(true);
        Assert.True(HasMatchAll());
    }

    [Fact]
    public void Clear_all_resets_every_filter()
    {
        var filter = Ui.FilterFor(board.Id);
        filter.Keyword = "crash";
        filter.Priorities.Add(Priority.High);
        filter.Completion = CompletionFilter.Incomplete;
        var cut = Render<FilterPanel>(p => p.Add(c => c.Board, board).Add(c => c.Filter, filter));

        cut.FindAll("button").Single(b => b.TextContent == "Clear all").Click();

        Assert.False(filter.IsActive);
        Assert.Equal("", filter.Keyword);
    }

    [Fact]
    public void Choosing_a_label_on_the_board_page_hides_non_matching_cards()
    {
        var cut = Render<BoardPage>(p => p.Add(c => c.BoardId, board.Id));
        Assert.Equal(["Dark mode", "Fix login crash", "Write deploy guide"], VisibleTitles(cut));

        cut.Find("button[aria-label='Filter cards']").Click();
        cut.WaitForElement(".pm-filter-panel");
        cut.FindAll(".pm-filter-panel label.pm-check").Single(l => l.QuerySelector(".pm-label")?.TextContent == "Bug").QuerySelector("input")!.Change(true);

        cut.WaitForAssertion(() => Assert.Equal(["Fix login crash"], VisibleTitles(cut)));
        Assert.Equal([Label(board, "Bug").Id], Ui.FilterFor(board.Id).LabelIds);
        Assert.Contains("1 of 3 cards match the filter.", cut.Find(".pm-filter-bar").TextContent);
        Assert.Equal("1 of 2", cut.Find($"section[data-list-id='{List(board, "To Do").Id}'] .pm-list-count").TextContent);
    }

    [Fact]
    public void Typing_a_keyword_on_the_board_page_filters_cards_after_a_short_pause()
    {
        var cut = Render<BoardPage>(p => p.Add(c => c.BoardId, board.Id));
        cut.Find("button[aria-label='Filter cards']").Click();
        cut.WaitForElement("#pm-filter-keyword");

        cut.Find("#pm-filter-keyword").Input("deploy");

        Assert.Equal("deploy", Ui.FilterFor(board.Id).Keyword);
        cut.WaitForAssertion(() => Assert.Equal(["Write deploy guide"], VisibleTitles(cut)));
    }

    [Fact]
    public void Clearing_filters_from_the_board_bar_shows_all_cards_again()
    {
        var filter = Ui.FilterFor(board.Id);
        filter.Priorities.Add(Priority.High);
        var cut = Render<BoardPage>(p => p.Add(c => c.BoardId, board.Id));
        Assert.Equal(["Dark mode"], VisibleTitles(cut));

        cut.FindAll(".pm-filter-bar button").Single(b => b.TextContent == "Clear all filters").Click();

        Assert.False(filter.IsActive);
        cut.WaitForAssertion(() => Assert.Equal(3, VisibleTitles(cut).Count));
        Assert.Empty(cut.FindAll(".pm-filter-bar"));
    }
}
