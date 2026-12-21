using SotoLabs.Projects.Components.Cards;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.ComponentTests;

public sealed class CardDialogTests : ProjectsTestContext
{
    private readonly Board board;
    private readonly TaskCard card;

    public CardDialogTests()
    {
        (_, board) = CreateBoard();
        card = Cards.Create(List(board, "To Do").Id, "Ship the beta");
    }

    private IRenderedComponent<CardDialog> RenderDialog() => Render<CardDialog>(p => p.Add(c => c.Card, card));

    [Fact]
    public void Shows_title_list_board_and_card_number()
    {
        var cut = RenderDialog();

        Assert.Equal("Ship the beta", cut.Find("textarea#pm-card-title").GetAttribute("value"));
        Assert.Equal(List(board, "To Do").Id, cut.Find("select[aria-label=List]").GetAttribute("value"));
        Assert.Equal("Roadmap", cut.Find($".pm-cd-sub a[href='projects/b/{board.Id}']").TextContent);
        Assert.Contains($"#{card.Number}", cut.Find(".pm-cd-sub").TextContent);
    }

    [Fact]
    public void Description_markdown_is_rendered_and_raw_html_is_encoded()
    {
        Cards.SetDescription(card, "This is **bold** and *calm*.\n\n<img src=x onerror=alert(1)><script>alert(2)</script>");

        var cut = RenderDialog();

        var view = cut.Find(".pm-desc-view.pm-markdown");
        Assert.Equal("bold", view.QuerySelector("strong")!.TextContent);
        Assert.Equal("calm", view.QuerySelector("em")!.TextContent);
        Assert.Empty(view.QuerySelectorAll("img"));
        Assert.Empty(cut.FindAll("script"));
        Assert.Contains("<img src=x onerror=alert(1)><script>alert(2)</script>", view.TextContent);
    }

    [Fact]
    public void Markdown_links_only_allow_http_and_open_safely()
    {
        Cards.SetDescription(card, "[docs](https://example.com/docs) and [bad](javascript:alert(1))");

        var cut = RenderDialog();

        var links = cut.FindAll(".pm-desc-view a");
        var link = Assert.Single(links);
        Assert.Equal("https://example.com/docs", link.GetAttribute("href"));
        Assert.Equal("_blank", link.GetAttribute("target"));
        Assert.Contains("noopener", link.GetAttribute("rel"));
    }

    [Fact]
    public void Subtasks_can_be_added_from_the_composer_one_per_line()
    {
        var cut = RenderDialog();

        cut.Find($"textarea#add-subtask-{card.Id}").Input("Write migration\n- Update API\n");
        cut.Find(".pm-subtask-add button").Click();

        Assert.Equal(["Write migration", "Update API"], Store.FindCard(card.Id)!.Subtasks.Select(s => s.Title));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".pm-subtask").Count));
        Assert.Contains("0 of 2 done", cut.Find(".pm-subtasks-summary").TextContent);
        Assert.Equal("", cut.Find($"textarea#add-subtask-{card.Id}").GetAttribute("value") ?? "");
    }

    [Fact]
    public void Subtask_status_select_and_checkbox_update_the_store()
    {
        var subtask = Cards.AddSubtask(card, "Write migration")!;
        var cut = RenderDialog();

        cut.Find("select.pm-subtask-status").Change(nameof(SubtaskStatus.InProgress));
        Assert.Equal(SubtaskStatus.InProgress, Store.FindCard(card.Id)!.Subtasks[0].Status);
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".pm-subtask.pm-subtask-progress")));
        Assert.Contains("1 in progress", cut.Find(".pm-subtasks-summary").TextContent);

        cut.Find($".pm-subtask[data-subtask-id='{subtask.Id}'] input[type=checkbox]").Change(true);
        Assert.True(Store.FindCard(card.Id)!.Subtasks[0].IsDone);
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".pm-subtask.pm-subtask-done")));
    }

    [Fact]
    public void Subtask_notes_are_rendered_as_safe_markdown_and_can_be_edited()
    {
        var subtask = Cards.AddSubtask(card, "Write migration")!;
        Cards.EditSubtask(card, subtask.Id, "Write migration", "Use **batches**.<script>alert(1)</script>", null);
        var cut = RenderDialog();

        var notes = cut.Find(".pm-subtask-notes");
        Assert.Equal("batches", notes.QuerySelector("strong")!.TextContent);
        Assert.Empty(cut.FindAll("script"));

        cut.Find(".pm-subtask-title").Click();
        cut.Find($"input#subtask-title-{subtask.Id}").Input("Write the migration");
        cut.Find("textarea[aria-label='Subtask notes']").Input("Done in two steps.");
        cut.FindAll(".pm-subtask-editor button").Single(b => b.TextContent == "Save").Click();

        var stored = Store.FindCard(card.Id)!.Subtasks.Single();
        Assert.Equal("Write the migration", stored.Title);
        Assert.Equal("Done in two steps.", stored.Notes);
    }

    [Fact]
    public void A_comment_can_be_converted_to_subtasks()
    {
        Cards.AddComment(card, "- Update schema\n- Backfill data");
        var cut = RenderDialog();

        cut.FindAll(".pm-comment button").Single(b => b.TextContent == "Convert to subtasks").Click();

        var stored = Store.FindCard(card.Id)!;
        Assert.Equal(["Update schema", "Backfill data"], stored.Subtasks.Select(s => s.Title));
        Assert.Empty(stored.Comments);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".pm-subtask").Count));
    }

    [Fact]
    public void Changing_the_priority_select_updates_the_card_in_the_store()
    {
        var cut = RenderDialog();

        cut.Find("select#pm-cd-priority").Change(nameof(Priority.Critical));

        Assert.Equal(Priority.Critical, Store.FindCard(card.Id)!.Priority);
        Assert.Equal("Change priority", Store.UndoLabel);
        cut.WaitForAssertion(() => Assert.Equal("Critical", cut.Find("select#pm-cd-priority").GetAttribute("value")));
    }

    [Fact]
    public void Toggling_complete_updates_the_store_and_shows_completion()
    {
        var cut = RenderDialog();

        cut.Find("input[aria-label=Complete]").Change(true);

        Assert.True(Store.FindCard(card.Id)!.IsComplete);
        cut.WaitForAssertion(() => Assert.Contains("Completed", cut.Find(".pm-cd-sub .pm-badge-done").TextContent));

        cut.Find("input[aria-label=Complete]").Change(false);

        Assert.False(Store.FindCard(card.Id)!.IsComplete);
    }

    [Fact]
    public void Moving_to_the_done_list_moves_the_card_and_runs_the_board_rule()
    {
        var done = List(board, "Done");
        var cut = RenderDialog();

        cut.Find("select[aria-label=List]").Change(done.Id);

        var stored = Store.FindCard(card.Id)!;
        Assert.Equal(done.Id, stored.ListId);
        Assert.True(stored.IsComplete); // Basic Kanban: "enters Done → mark complete"
    }

    [Fact]
    public void Start_date_after_due_date_shows_an_error()
    {
        var cut = RenderDialog();

        cut.Find("input#pm-cd-due").Change("2026-03-12");
        cut.Find("input#pm-cd-start").Change("2026-03-15");

        Assert.Equal(new DateOnly(2026, 3, 12), Store.FindCard(card.Id)!.DueDate);
        Assert.Equal("The start date is after the due date.", cut.Find(".pm-error-text").TextContent);
    }

    [Fact]
    public void Overdue_card_shows_overdue_badge_next_to_due_date()
    {
        Cards.SetDates(card, null, Today.AddDays(-2), null);

        var cut = RenderDialog();

        Assert.Equal("Overdue", cut.Find("label[for=pm-cd-due] .pm-badge-due-Overdue").TextContent);
        Assert.Equal("2026-03-08", cut.Find("input#pm-cd-due").GetAttribute("value"));
    }

    [Fact]
    public void Archived_card_shows_banner_and_restore_restores_it()
    {
        Cards.Archive(card);
        var cut = RenderDialog();

        var banner = cut.Find(".pm-banner");
        Assert.Contains("This card is archived.", banner.TextContent);

        banner.QuerySelectorAll("button").Single(b => b.TextContent == "Restore").Click();

        Assert.False(Store.FindCard(card.Id)!.IsArchived);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".pm-banner")));
    }

    [Fact]
    public void Active_card_has_no_archived_banner()
    {
        var cut = RenderDialog();

        Assert.Empty(cut.FindAll(".pm-banner"));
    }

    [Fact]
    public void Editing_and_saving_the_description_updates_the_store()
    {
        var cut = RenderDialog();

        cut.Find(".pm-desc-empty").Click();
        cut.Find("textarea#pm-cd-desc").Input("New **plan**  ");
        cut.FindAll("button").Single(b => b.TextContent == "Save").Click();

        Assert.Equal("New **plan**", Store.FindCard(card.Id)!.Description);
        cut.WaitForAssertion(() => Assert.Equal("plan", cut.Find(".pm-desc-view strong").TextContent));
    }

    [Fact]
    public void An_unsaved_description_draft_is_restored_on_open()
    {
        Module.Setup<string?>("getItem", $"sotolabs.projects.draft.{card.Id}").SetResult("Half-written *notes*");

        var cut = RenderDialog();

        Assert.Equal("Restored your unsaved draft.", cut.Find(".pm-draft-note").TextContent);
        Assert.Equal("Half-written *notes*", cut.Find("textarea#pm-cd-desc").GetAttribute("value"));
        Assert.Equal("", Store.FindCard(card.Id)!.Description); // only a draft until saved
    }

    [Fact]
    public void Adding_a_comment_stores_it_and_renders_it_safely()
    {
        var cut = RenderDialog();

        cut.Find("textarea[aria-label='New comment']").Input("Looks **good** <b>raw</b>");
        cut.FindAll("button").Single(b => b.TextContent == "Save comment").Click();

        var comment = Assert.Single(Store.FindCard(card.Id)!.Comments);
        Assert.Equal("Looks **good** <b>raw</b>", comment.Text);
        cut.WaitForAssertion(() =>
        {
            var body = cut.Find(".pm-comment-body");
            Assert.Equal("good", body.QuerySelector("strong")!.TextContent);
            Assert.Empty(body.QuerySelectorAll("b"));
        });
    }

    [Fact]
    public void Close_button_clears_the_open_card()
    {
        Ui.OpenCard(card.Id);
        var cut = RenderDialog();

        cut.Find("button.pm-cd-close").Click();

        Assert.Null(Ui.OpenCardId);
    }
}
