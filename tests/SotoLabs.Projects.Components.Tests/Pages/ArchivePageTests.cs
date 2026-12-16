using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Pages;

namespace SotoLabs.Projects.ComponentTests;

public sealed class ArchivePageTests : ProjectsTestContext
{
    private readonly Board board;
    private readonly TaskCard archived;
    private readonly TaskCard active;

    public ArchivePageTests()
    {
        (_, board) = CreateBoard();
        archived = Cards.Create(List(board, "To Do").Id, "Old idea");
        active = Cards.Create(List(board, "To Do").Id, "Current work");
        Cards.Archive(archived);
    }

    private static List<string> ListedTitles(IRenderedComponent<ArchivePage> cut) =>
        cut.FindAll(".pm-archive-list li .pm-archive-title").Select(t => t.TextContent).ToList();

    [Fact]
    public void Lists_archived_cards_only_with_their_board_and_list()
    {
        var cut = Render<ArchivePage>();

        Assert.Equal(["Old idea"], ListedTitles(cut));
        Assert.Contains("Roadmap › To Do", cut.Find(".pm-archive-list li").TextContent);
        Assert.Equal("1", cut.Find("button[role=tab].active .pm-count").TextContent);
    }

    [Fact]
    public void Restore_button_restores_the_card_and_removes_it_from_the_list()
    {
        var cut = Render<ArchivePage>();

        cut.FindAll(".pm-archive-list li button").Single(b => b.TextContent.Contains("Restore")).Click();

        Assert.False(Store.FindCard(archived.Id)!.IsArchived);
        Assert.Contains(Store.ActiveCardsIn(List(board, "To Do").Id), c => c.Id == archived.Id);
        cut.WaitForAssertion(() => Assert.Contains("No archived cards", cut.Find(".pm-empty").TextContent));
        Assert.Contains(Ui.Toasts, t => t.Message == "Restored “Old idea” to To Do.");
    }

    [Fact]
    public void Delete_asks_for_confirmation_and_deletes_only_when_confirmed()
    {
        var cut = Render<ArchivePage>();

        cut.FindAll(".pm-archive-list li button").Single(b => b.TextContent.Contains("Delete")).Click();
        Assert.Equal("Delete card permanently?", Ui.Confirmation?.Title);
        Assert.NotNull(Store.FindCard(archived.Id));

        cut.InvokeAsync(() => Ui.ResolveConfirmation(true));

        cut.WaitForAssertion(() => Assert.Null(Store.FindCard(archived.Id)));
        Assert.NotNull(Store.FindCard(active.Id));
    }

    [Fact]
    public void Cancelling_the_delete_confirmation_keeps_the_card()
    {
        var cut = Render<ArchivePage>();

        cut.FindAll(".pm-archive-list li button").Single(b => b.TextContent.Contains("Delete")).Click();
        cut.InvokeAsync(() => Ui.ResolveConfirmation(false));

        Assert.NotNull(Store.FindCard(archived.Id));
        Assert.Equal(["Old idea"], ListedTitles(cut));
    }

    [Fact]
    public void Search_narrows_the_archived_cards()
    {
        var other = Cards.Create(List(board, "Backlog").Id, "Retired experiment");
        Cards.Archive(other);
        var cut = Render<ArchivePage>();
        Assert.Equal(2, ListedTitles(cut).Count);

        cut.Find("input[aria-label='Search archived items']").Input("experiment");

        Assert.Equal(["Retired experiment"], ListedTitles(cut));
    }

    [Fact]
    public void Archived_lists_and_boards_appear_on_their_tabs_and_can_be_restored()
    {
        var review = List(board, "Review");
        Lists.Archive(review);
        var cut = Render<ArchivePage>();

        cut.FindAll("button[role=tab]").Single(b => b.TextContent.StartsWith("Lists")).Click();
        Assert.Equal(["Review"], ListedTitles(cut));

        cut.FindAll(".pm-archive-list li button").Single(b => b.TextContent.Contains("Restore")).Click();

        Assert.False(Store.FindList(review.Id)!.IsArchived);
        cut.WaitForAssertion(() => Assert.Contains("No archived lists", cut.Find(".pm-empty").TextContent));
    }
}
