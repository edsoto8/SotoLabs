using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Notepad.Components;

namespace SotoLabs.Tests.Components;

public class GoToLineDialogTests : NotepadTestContext
{
    [Theory]
    [InlineData("1", 10, 1)]
    [InlineData("10", 10, 10)]
    [InlineData(" 7 ", 10, 7)]
    [InlineData("+3", 10, 3)]
    [InlineData("1", 1, 1)]
    public void Validate_accepts_lines_in_range(string input, int total, int expected)
    {
        Assert.Equal((expected, (string?)null), GoToLineDialog.Validate(input, total));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("11")]
    [InlineData("2147483647")]
    public void Validate_rejects_lines_out_of_range(string input)
    {
        var (line, error) = GoToLineDialog.Validate(input, 10);
        Assert.Null(line);
        Assert.Equal("The line number is beyond the total number of lines (10).", error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("3x")]
    [InlineData("99999999999")]
    public void Validate_rejects_non_numbers(string? input)
    {
        Assert.Equal((null, "Enter a whole number."), GoToLineDialog.Validate(input, 10));
    }

    [Fact]
    public void Shows_current_and_total_lines_and_prefills_current_line()
    {
        var cut = Render<GoToLineDialog>(p => p.Add(x => x.CurrentLine, 4).Add(x => x.TotalLines, 12));
        Assert.Contains("Line number (1 – 12)", cut.Find("label").TextContent);
        Assert.Contains("You're on line 4 of 12.", cut.Find("#np-goto-help").TextContent);
        Assert.Equal("4", cut.Find("#np-goto-input").GetAttribute("value"));
        Assert.Equal("dialog", cut.Find(".np-dialog").GetAttribute("role"));
    }

    [Fact]
    public void Submit_valid_line_raises_OnGo()
    {
        int? went = null;
        var cut = Render<GoToLineDialog>(p => p
            .Add(x => x.TotalLines, 12)
            .Add(x => x.OnGo, (int line) => went = line));

        cut.Find("#np-goto-input").Input("9");
        cut.Find("form").Submit();

        Assert.Equal(9, went);
    }

    [Fact]
    public void Submit_invalid_line_shows_error_and_does_not_raise_OnGo()
    {
        var called = false;
        var cut = Render<GoToLineDialog>(p => p
            .Add(x => x.TotalLines, 3)
            .Add(x => x.OnGo, (int _) => called = true));

        cut.Find("#np-goto-input").Input("5");
        cut.Find("form").Submit();

        Assert.False(called);
        var help = cut.Find("#np-goto-help");
        Assert.Equal("alert", help.GetAttribute("role"));
        Assert.Contains("beyond the total number of lines (3)", help.TextContent);
        Assert.Equal("true", cut.Find("#np-goto-input").GetAttribute("aria-invalid"));
    }

    [Fact]
    public void Escape_and_cancel_button_raise_OnCancel()
    {
        var cancels = 0;
        var cut = Render<GoToLineDialog>(p => p.Add(x => x.OnCancel, () => cancels++));

        cut.Find(".np-dialog").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.Find("button[type=button]").Click();

        Assert.Equal(2, cancels);
    }
}

public class RenameDialogTests : NotepadTestContext
{
    [Theory]
    [InlineData("notes.txt", "notes.txt")]
    [InlineData("  padded name.md  ", "padded name.md")]
    [InlineData("日本語.txt", "日本語.txt")]
    [InlineData(".gitignore", ".gitignore")]
    [InlineData("a", "a")]
    public void Validate_accepts_and_trims(string input, string expected)
    {
        Assert.Equal((expected, (string?)null), RenameDialog.Validate(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_rejects_empty(string? input)
    {
        Assert.Equal((null, "Enter a name."), RenameDialog.Validate(input));
    }

    [Theory]
    [InlineData("a\\b")]
    [InlineData("a/b")]
    [InlineData("c:file")]
    [InlineData("star*")]
    [InlineData("what?")]
    [InlineData("\"quoted\"")]
    [InlineData("<tag>")]
    [InlineData("pipe|")]
    public void Validate_rejects_reserved_characters(string input)
    {
        var (name, error) = RenameDialog.Validate(input);
        Assert.Null(name);
        Assert.StartsWith("A file name can't contain any of these characters", error);
    }

    [Theory]
    [InlineData("tab\there")]
    [InlineData("new\nline")]
    [InlineData("nul\0")]
    [InlineData("c1\u0085c1")]
    public void Validate_rejects_control_characters(string input)
    {
        Assert.Equal((null, "A file name can't contain control characters."), RenameDialog.Validate(input));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("...")]
    [InlineData(" .. ")]
    public void Validate_rejects_dots_only(string input)
    {
        Assert.Equal((null, "Enter a valid name."), RenameDialog.Validate(input));
    }

    [Fact]
    public void Submit_raises_OnSubmit_with_trimmed_name()
    {
        string? submitted = null;
        var cut = Render<RenameDialog>(p => p
            .Add(x => x.Title, "Download")
            .Add(x => x.SubmitLabel, "Save")
            .Add(x => x.InitialValue, "Untitled")
            .Add(x => x.OnSubmit, (string name) => submitted = name));

        Assert.Equal("Download", cut.Find("h2").TextContent);
        Assert.Equal("Untitled", cut.Find("#np-rename-input").GetAttribute("value"));
        cut.Find("#np-rename-input").Input("  report.txt ");
        cut.Find("form").Submit();

        Assert.Equal("report.txt", submitted);
    }

    [Fact]
    public void Submit_invalid_name_shows_error()
    {
        var called = false;
        var cut = Render<RenameDialog>(p => p
            .Add(x => x.Help, "Help text")
            .Add(x => x.OnSubmit, (string _) => called = true));

        Assert.Equal("Help text", cut.Find("#np-rename-help").TextContent.Trim());
        cut.Find("#np-rename-input").Input("a/b");
        cut.Find("form").Submit();

        Assert.False(called);
        Assert.Contains("can't contain", cut.Find("#np-rename-help").TextContent);
    }
}
