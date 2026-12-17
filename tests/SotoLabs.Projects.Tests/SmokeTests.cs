namespace SotoLabs.Projects.Tests;

public class SmokeTests
{
    [Fact]
    public void NewBoard_HasDefaultListsAndLabels()
    {
        var app = new TestApp();
        Assert.Equal(["Backlog", "To Do", "In Progress", "Review", "Done"], app.BoardLists.Select(l => l.Name));
        Assert.Equal(8, app.Board.Labels.Count);
    }
}
