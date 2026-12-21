using SotoLabs.Projects.Components.Board;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.ComponentTests;

public sealed class CardTileTests : ProjectsTestContext
{
    private readonly Board board;
    private readonly TaskCard card;

    public CardTileTests()
    {
        (_, board) = CreateBoard();
        card = Cards.Create(List(board, "To Do").Id, "Write release notes");
    }

    private IRenderedComponent<CardTile> RenderTile(Action<TaskCard>? onOpen = null, Action<TaskCard>? onToggle = null) =>
        Render<CardTile>(p => p
            .Add(c => c.Card, card)
            .Add(c => c.Board, board)
            .Add(c => c.Now, Clock.Now)
            .Add(c => c.OnOpen, onOpen ?? (_ => { }))
            .Add(c => c.OnToggleComplete, onToggle ?? (_ => { })));

    [Fact]
    public void Shows_title_label_chips_and_priority_badge()
    {
        Cards.ToggleLabel(card, Label(board, "Bug").Id);
        Cards.ToggleLabel(card, Label(board, "Feature").Id);
        Cards.SetPriority(card, Priority.High);

        var cut = RenderTile();

        Assert.Equal("Write release notes", cut.Find(".pm-card-title-text").TextContent);
        Assert.Equal(["Bug", "Feature"], cut.FindAll(".pm-card-labels .pm-label").Select(l => l.TextContent));
        Assert.Equal("High", cut.Find(".pm-prio").TextContent);
        Assert.Contains("High priority", cut.Find(".pm-card").GetAttribute("aria-label"));
    }

    [Fact]
    public void A_plain_card_has_no_labels_and_no_badges()
    {
        var cut = RenderTile();

        Assert.Empty(cut.FindAll(".pm-card-labels"));
        Assert.Empty(cut.FindAll(".pm-badges"));
        Assert.Equal("Write release notes", cut.Find(".pm-card").GetAttribute("aria-label"));
    }

    [Fact]
    public void Past_due_date_is_shown_as_overdue()
    {
        Cards.SetDates(card, null, Today.AddDays(-1), null);

        var cut = RenderTile();

        var badge = cut.Find(".pm-badge.pm-badge-due-Overdue");
        Assert.Equal("Overdue", badge.GetAttribute("title"));
        Assert.Contains("Mar 9", badge.TextContent);
        Assert.Contains("overdue", cut.Find(".pm-card").GetAttribute("aria-label"));
    }

    [Fact]
    public void Due_date_beyond_the_due_soon_window_is_upcoming_and_not_announced()
    {
        Cards.SetDates(card, null, Today.AddDays(10), null);

        var cut = RenderTile();

        var badge = cut.Find(".pm-badge.pm-badge-due-Upcoming");
        Assert.Contains("Mar 20", badge.TextContent);
        Assert.Empty(cut.FindAll(".pm-badge-due-Overdue"));
        Assert.Equal("Write release notes", cut.Find(".pm-card").GetAttribute("aria-label"));
    }

    [Fact]
    public void Due_state_follows_the_now_parameter_not_the_wall_clock()
    {
        Cards.SetDates(card, null, Today.AddDays(1), null);
        var cut = RenderTile();
        Assert.NotEmpty(cut.FindAll(".pm-badge-due-DueSoon"));

        // Two days later the same card is overdue; the tile re-renders because Now changed.
        cut.Render(p => p.Add(c => c.Now, Clock.Now.AddDays(2)));

        Assert.NotEmpty(cut.FindAll(".pm-badge-due-Overdue"));
        Assert.Empty(cut.FindAll(".pm-badge-due-DueSoon"));
    }

    [Fact]
    public void Checklist_badge_counts_done_items_and_is_marked_done_when_all_are()
    {
        var checklist = Cards.AddChecklist(card, "Steps");
        var first = Cards.AddItem(card, checklist.Id, "Draft")!;
        var second = Cards.AddItem(card, checklist.Id, "Review")!;
        Cards.AddItem(card, checklist.Id, "Publish");
        Cards.ToggleItem(card, checklist.Id, first.Id);

        var cut = RenderTile();
        var badge = cut.Find(".pm-badge[title^='Checklist items']");
        Assert.Equal("1/3", badge.TextContent.Trim());
        Assert.DoesNotContain("pm-badge-done", badge.ClassList);

        Clock.Advance();
        Cards.ToggleItem(card, checklist.Id, second.Id);
        Cards.ToggleItem(card, checklist.Id, checklist.Items[2].Id);
        cut.Render();

        badge = cut.Find(".pm-badge[title^='Checklist items']");
        Assert.Equal("3/3", badge.TextContent.Trim());
        Assert.Contains("pm-badge-done", badge.ClassList);
    }

    [Fact]
    public void Subtask_badge_counts_done_subtasks_separately_from_checklists()
    {
        var added = Cards.AddSubtasks(card, ["Design", "Build", "Ship"]);
        Cards.SetSubtaskStatus(card, added[0].Id, SubtaskStatus.Done);
        Cards.SetSubtaskStatus(card, added[1].Id, SubtaskStatus.InProgress);

        var cut = RenderTile();
        var badge = cut.Find(".pm-badge[title^='Subtasks']");
        Assert.StartsWith("1/3", badge.TextContent.Trim());
        Assert.DoesNotContain("pm-badge-done", badge.ClassList);
        Assert.Empty(cut.FindAll(".pm-badge[title^='Checklist items']"));

        Clock.Advance();
        Cards.SetSubtaskStatus(card, added[1].Id, SubtaskStatus.Done);
        Cards.SetSubtaskStatus(card, added[2].Id, SubtaskStatus.Done);
        cut.Render();

        badge = cut.Find(".pm-badge[title^='Subtasks']");
        Assert.StartsWith("3/3", badge.TextContent.Trim());
        Assert.Contains("pm-badge-done", badge.ClassList);
    }

    [Fact]
    public void Html_in_the_title_is_rendered_as_text_not_as_elements()
    {
        const string title = "<script>alert(1)</script><img src=x onerror=alert(2)>";
        Cards.Rename(card, title);
        Cards.SetDescription(card, "<img src=y onerror=alert(3)>");

        var cut = RenderTile();

        Assert.Empty(cut.FindAll("script"));
        Assert.Empty(cut.FindAll("img"));
        Assert.Equal(title, cut.Find(".pm-card-title-text").TextContent);
        Assert.Equal(1, cut.Find(".pm-card-title-text").ChildNodes.Length); // a single text node
        Assert.StartsWith("&lt;script&gt;", cut.Find(".pm-card-title-text").InnerHtml);
    }

    [Fact]
    public void Clicking_the_card_invokes_OnOpen_with_the_card()
    {
        TaskCard? opened = null;
        var cut = RenderTile(onOpen: c => opened = c);

        cut.Find(".pm-card").Click();

        Assert.Same(card, opened);
    }

    [Fact]
    public void Clicking_the_complete_check_toggles_without_opening_the_card()
    {
        TaskCard? opened = null, toggled = null;
        var cut = RenderTile(onOpen: c => opened = c, onToggle: c => toggled = c);

        cut.Find("button.pm-complete-check").Click();

        Assert.Same(card, toggled);
        Assert.Null(opened);
    }

    [Fact]
    public void Complete_card_without_due_date_shows_done_badge()
    {
        Cards.SetComplete(card, true);

        var cut = RenderTile();

        Assert.Contains("pm-complete", cut.Find(".pm-card").ClassList);
        Assert.Contains("Done", cut.Find(".pm-badge-done").TextContent);
        Assert.Equal("Mark incomplete", cut.Find("button.pm-complete-check").GetAttribute("aria-label"));
    }
}
