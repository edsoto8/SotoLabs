using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class DocumentTitleTests
{
    [Theory]
    [InlineData("Shopping list", "Shopping list")]
    [InlineData("  Shopping   list  ", "Shopping list")]
    [InlineData("# Release checklist", "Release checklist")]
    [InlineData("### Notes for **Monday**", "Notes for Monday")]
    [InlineData("- buy milk", "buy milk")]
    [InlineData("* [ ] call Sam", "call Sam")]
    [InlineData("1. First step", "First step")]
    [InlineData("> quoted idea", "quoted idea")]
    [InlineData("`code` and _emphasis_", "code and emphasis")]
    [InlineData("Q3: plan/budget?", "Q3 plan budget")]
    [InlineData("<b>bold</b>", "b bold b")]
    [InlineData("Meeting notes.", "Meeting notes")]
    [InlineData("v1.2 release", "v1.2 release")]
    [InlineData("Café résumé 東京", "Café résumé 東京")]
    [InlineData("Hello 😀 world", "Hello 😀 world")]
    [InlineData("tab\tseparated", "tab separated")]
    public void Takes_plain_words_from_the_first_line(string line, string expected) =>
        Assert.Equal(expected, DocumentTitle.FromFirstLine(line));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("#")]
    [InlineData("---")]
    [InlineData("***")]
    [InlineData("* * *")]
    [InlineData("<>:/|?*")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("...")]
    public void Lines_without_usable_words_give_no_title(string? line) =>
        Assert.Null(DocumentTitle.FromFirstLine(line));

    [Fact]
    public void Long_lines_are_cut_at_a_word_boundary()
    {
        var title = DocumentTitle.FromFirstLine("The quick brown fox jumps over the lazy dog and keeps running far away");
        Assert.Equal("The quick brown fox jumps over the lazy", title);
        Assert.True(title!.Length <= DocumentTitle.MaxLength);
    }

    [Fact]
    public void A_single_long_word_is_cut_at_the_limit()
    {
        var title = DocumentTitle.FromFirstLine(new string('a', 100));
        Assert.Equal(DocumentTitle.MaxLength, title!.Length);
    }

    [Fact]
    public void Surrogate_pairs_are_never_split()
    {
        var title = DocumentTitle.FromFirstLine(new string('a', DocumentTitle.MaxLength - 1) + "😀😀");
        Assert.False(char.IsHighSurrogate(title![^1]));
    }

    [Fact]
    public void Titles_are_valid_file_names()
    {
        var invalid = new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };
        foreach (var line in new[] { "a/b\\c:d*e?f\"g<h>i|j", "\u0001control\u001f chars", "\uFEFFwith BOM" })
        {
            var title = DocumentTitle.FromFirstLine(line)!;
            Assert.DoesNotContain(title, c => invalid.Contains(c) || char.IsControl(c));
            Assert.False(title.EndsWith('.') || title.EndsWith(' '));
        }
    }
}

public class NotepadDocumentTitleTests
{
    [Fact]
    public void Untitled_document_shows_its_first_words_until_saved()
    {
        var doc = new NotepadDocument();
        Assert.Equal("Untitled", doc.DisplayName);
        Assert.Equal("Untitled.txt", doc.SuggestedFileName);

        doc.ContentTitle = "Shopping list";
        Assert.Equal("Shopping list", doc.DisplayName);
        Assert.Equal("Shopping list.txt", doc.SuggestedFileName);

        doc.IsUntitled = false;
        doc.Name = "groceries.md";
        Assert.Equal("groceries.md", doc.DisplayName);
        Assert.Equal("groceries.md", doc.SuggestedFileName);
    }

    [Fact]
    public void A_name_from_the_text_always_gets_txt_even_with_a_dot()
    {
        var doc = new NotepadDocument { ContentTitle = "v1.2 release" };
        Assert.Equal("v1.2 release.txt", doc.SuggestedFileName);
    }

    [Fact]
    public void A_chosen_name_wins_over_the_text()
    {
        var doc = new NotepadDocument { ContentTitle = "Shopping list", Name = "My plan", HasCustomName = true };
        Assert.Equal("My plan", doc.DisplayName);
        Assert.Equal("My plan.txt", doc.SuggestedFileName);
    }

    [Fact]
    public void Snapshot_keeps_the_title_and_the_chosen_name_flag()
    {
        var doc = new NotepadDocument { ContentTitle = "Shopping list", HasCustomName = true, Name = "Mine" };
        var copy = NotepadDocument.FromSnapshot(doc.ToSnapshot());
        Assert.Equal("Shopping list", copy.ContentTitle);
        Assert.True(copy.HasCustomName);
        Assert.Equal("Mine", copy.DisplayName);
    }
}
