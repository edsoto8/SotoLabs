using SotoLabs.Projects.Components.Board;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.ComponentTests;

public sealed class ListColumnTests : ProjectsTestContext
{
    private readonly Board board;
    private readonly BoardList todo;

    public ListColumnTests()
    {
        (_, board) = CreateBoard();
        todo = List(board, "To Do");
    }

    private void AddCards(params string[] titles)
    {
        foreach (var title in titles) Cards.Create(todo.Id, title);
    }

    private IRenderedComponent<ListColumn> RenderList(IReadOnlyList<TaskCard>? visible = null, bool filtering = false, bool composerOpen = false)
    {
        var active = Store.ActiveCardsIn(todo.Id);
        return Render<ListColumn>(p => p
            .Add(c => c.List, todo)
            .Add(c => c.Board, board)
            .Add(c => c.VisibleCards, visible ?? active)
            .Add(c => c.TotalActive, active.Count)
            .Add(c => c.Filtering, filtering)
            .Add(c => c.Now, Clock.Now)
            .Add(c => c.ComposerOpen, composerOpen));
    }

    [Fact]
    public void Shows_its_cards_in_order_and_the_card_count()
    {
        AddCards("First", "Second", "Third");

        var cut = RenderList();

        Assert.Equal(["First", "Second", "Third"], cut.FindAll(".pm-card-title-text").Select(t => t.TextContent));
        Assert.Equal("3", cut.Find(".pm-list-count").TextContent);
        Assert.Equal("To Do list, 3", cut.Find("section.pm-list").GetAttribute("aria-label"));
    }

    [Fact]
    public void While_filtering_the_count_shows_visible_of_total()
    {
        AddCards("Alpha", "Beta", "Gamma");
        var visible = Store.ActiveCardsIn(todo.Id).Where(c => c.Title == "Beta").ToList();

        var cut = RenderList(visible, filtering: true);

        Assert.Equal("1 of 3", cut.Find(".pm-list-count").TextContent);
        Assert.Equal(["Beta"], cut.FindAll(".pm-card-title-text").Select(t => t.TextContent));
    }

    [Fact]
    public void Over_the_wip_limit_the_list_and_count_are_flagged()
    {
        Lists.SetWipLimit(todo, 2);
        AddCards("One", "Two", "Three");

        var cut = RenderList();

        Assert.Contains("pm-over-limit", cut.Find("section.pm-list").ClassList);
        var count = cut.Find(".pm-list-count");
        Assert.Contains("pm-over", count.ClassList);
        Assert.Equal("3 / 2", count.TextContent);
        Assert.Equal("Work-in-progress limit 2", count.GetAttribute("title"));
    }

    [Fact]
    public void At_the_wip_limit_the_list_is_not_flagged()
    {
        Lists.SetWipLimit(todo, 2);
        AddCards("One", "Two");

        var cut = RenderList();

        Assert.DoesNotContain("pm-over-limit", cut.Find("section.pm-list").ClassList);
        Assert.DoesNotContain("pm-over", cut.Find(".pm-list-count").ClassList);
        Assert.Equal("2 / 2", cut.Find(".pm-list-count").TextContent);
    }

    [Fact]
    public void Setting_a_wip_limit_from_the_list_menu_saves_it()
    {
        var cut = RenderList();

        cut.Find("button[aria-label='Actions for To Do']").Click();
        cut.FindAll(".pm-menu-item").Single(b => b.TextContent.Contains("Work-in-progress limit")).Click();
        cut.Find($"input#wip-{todo.Id}").Change("4");
        cut.FindAll("button.pm-btn-primary").Single(b => b.TextContent == "Save").Click();

        Assert.Equal(4, Store.FindList(todo.Id)!.WipLimit);
    }

    [Fact]
    public void The_composer_adds_a_card_to_this_list()
    {
        AddCards("Existing");
        var cut = RenderList(composerOpen: true);

        cut.Find("textarea[aria-label='New card title']").Input("  Fresh card  ");
        cut.Find("form.pm-composer").Submit();

        Assert.Equal(["Existing", "Fresh card"], Store.ActiveCardsIn(todo.Id).Select(c => c.Title));
    }

    [Fact]
    public void The_composer_ignores_a_blank_title()
    {
        var cut = RenderList(composerOpen: true);

        cut.Find("textarea[aria-label='New card title']").Input("   ");
        cut.Find("form.pm-composer").Submit();

        Assert.Empty(Store.ActiveCardsIn(todo.Id));
    }

    [Fact]
    public void Collapsed_list_hides_cards_but_keeps_the_count()
    {
        AddCards("Hidden");
        Lists.ToggleCollapsed(todo);

        var cut = RenderList();

        Assert.Contains("pm-list-collapsed", cut.Find("section.pm-list").ClassList);
        Assert.Empty(cut.FindAll(".pm-card"));
        Assert.Equal("1", cut.Find(".pm-list-count").TextContent);

        cut.Find("button[aria-label='Expand To Do']").Click();

        Assert.False(Store.FindList(todo.Id)!.IsCollapsed);
    }
}
