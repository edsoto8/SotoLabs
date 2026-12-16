using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Models;

public class NotepadSettingsTests
{
    [Fact]
    public void Defaults()
    {
        var s = new NotepadSettings();
        Assert.Equal(100, s.ZoomPercent);
        Assert.Equal(11, s.FontSize);
        Assert.Equal("Consolas", s.FontFamily);
        Assert.Equal(TextEncoding.Utf8, s.DefaultEncoding);
        Assert.Equal(LineEnding.CrLf, s.DefaultLineEnding);
        Assert.True(s.WordWrap);
        Assert.True(s.ShowStatusBar);
    }

    [Theory]
    [InlineData(0, NotepadSettings.MinZoom)]
    [InlineData(24, NotepadSettings.MinZoom)]
    [InlineData(25, 25)]
    [InlineData(500, 500)]
    [InlineData(501, NotepadSettings.MaxZoom)]
    [InlineData(int.MinValue, NotepadSettings.MinZoom)]
    [InlineData(int.MaxValue, NotepadSettings.MaxZoom)]
    public void Normalize_clamps_zoom(int zoom, int expected)
    {
        Assert.Equal(expected, new NotepadSettings { ZoomPercent = zoom }.Normalize().ZoomPercent);
    }

    [Theory]
    [InlineData(5, NotepadSettings.MinFontSize)]
    [InlineData(6, 6)]
    [InlineData(72, 72)]
    [InlineData(73, NotepadSettings.MaxFontSize)]
    public void Normalize_clamps_font_size(int size, int expected)
    {
        Assert.Equal(expected, new NotepadSettings { FontSize = size }.Normalize().FontSize);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(16, 16)]
    [InlineData(17, 16)]
    public void Normalize_clamps_tab_width(int width, int expected)
    {
        Assert.Equal(expected, new NotepadSettings { TabWidth = width }.Normalize().TabWidth);
    }

    [Fact]
    public void Normalize_keeps_known_fonts_and_resets_unknown()
    {
        Assert.Equal("Menlo", new NotepadSettings { FontFamily = "Menlo" }.Normalize().FontFamily);
        Assert.Equal("Consolas", new NotepadSettings { FontFamily = "menlo" }.Normalize().FontFamily);
        Assert.All(NotepadSettings.FontFamilies, f => Assert.Equal(f.Name, new NotepadSettings { FontFamily = f.Name }.Normalize().FontFamily));
    }

    [Fact]
    public void Normalize_returns_same_instance()
    {
        var s = new NotepadSettings();
        Assert.Same(s, s.Normalize());
    }

    [Fact]
    public void Clone_is_independent()
    {
        var s = new NotepadSettings { ZoomPercent = 120 };
        var clone = s.Clone();
        clone.ZoomPercent = 200;
        Assert.Equal(120, s.ZoomPercent);
        Assert.NotSame(s, clone);
    }

    [Theory]
    [InlineData(FontStyleOption.Regular, "400", "normal")]
    [InlineData(FontStyleOption.Italic, "400", "italic")]
    [InlineData(FontStyleOption.Bold, "700", "normal")]
    [InlineData(FontStyleOption.BoldItalic, "700", "italic")]
    public void Font_css(FontStyleOption style, string weight, string fontStyle)
    {
        var s = new NotepadSettings { FontStyle = style };
        Assert.Equal(weight, s.FontWeightCss);
        Assert.Equal(fontStyle, s.FontStyleCss);
    }

    [Fact]
    public void FontCss_falls_back_to_first_family()
    {
        Assert.Equal(NotepadSettings.FontFamilies[0].Css, new NotepadSettings { FontFamily = "nope" }.FontCss);
        Assert.Contains("Menlo", new NotepadSettings { FontFamily = "Menlo" }.FontCss);
    }

    [Fact]
    public void EffectiveFontSize_applies_zoom()
    {
        Assert.Equal(16.5, new NotepadSettings { FontSize = 11, ZoomPercent = 150 }.EffectiveFontSize);
    }
}

public class NotepadDocumentTests
{
    [Fact]
    public void Defaults()
    {
        var doc = new NotepadDocument();
        Assert.Equal(32, doc.Id.Length);
        Assert.NotEqual(doc.Id, new NotepadDocument().Id);
        Assert.Equal("Untitled", doc.Name);
        Assert.True(doc.IsUntitled);
        Assert.False(doc.IsModified);
        Assert.Equal(TextEncoding.Utf8, doc.Encoding);
        Assert.Equal(LineEnding.CrLf, doc.LineEnding);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void IsModified(bool text, bool format, bool expected)
    {
        Assert.Equal(expected, new NotepadDocument { TextModified = text, FormatModified = format }.IsModified);
    }

    [Theory]
    [InlineData("Untitled", "Untitled.txt")]
    [InlineData("notes", "notes.txt")]
    [InlineData("notes.md", "notes.md")]
    [InlineData("archive.tar.gz", "archive.tar.gz")]
    [InlineData(".gitignore", ".gitignore")]
    [InlineData("v1.2 notes", "v1.2 notes")]
    public void SuggestedFileName(string name, string expected)
    {
        Assert.Equal(expected, new NotepadDocument { Name = name }.SuggestedFileName);
    }

    [Fact]
    public void Snapshot_round_trip_preserves_persisted_fields()
    {
        var doc = new NotepadDocument
        {
            Id = "id1",
            Name = "file.txt",
            IsUntitled = false,
            HasFileHandle = true,
            TextModified = true,
            FormatModified = true,
            Encoding = TextEncoding.Utf16Be,
            OmitBom = true,
            LineEnding = LineEnding.Lf,
            HasMixedLineEndings = true,
            HasDecodingErrors = true,
            FileLastModified = 99,
        };

        var copy = NotepadDocument.FromSnapshot(doc.ToSnapshot());

        Assert.Equal(doc.Id, copy.Id);
        Assert.Equal(doc.Name, copy.Name);
        Assert.Equal(doc.IsUntitled, copy.IsUntitled);
        Assert.Equal(doc.HasFileHandle, copy.HasFileHandle);
        Assert.Equal(doc.TextModified, copy.TextModified);
        Assert.Equal(doc.FormatModified, copy.FormatModified);
        Assert.Equal(doc.Encoding, copy.Encoding);
        Assert.Equal(doc.OmitBom, copy.OmitBom);
        Assert.Equal(doc.LineEnding, copy.LineEnding);
        Assert.Equal(doc.HasMixedLineEndings, copy.HasMixedLineEndings);
        Assert.Equal(doc.HasDecodingErrors, copy.HasDecodingErrors);
        Assert.Equal(doc.FileLastModified, copy.FileLastModified);
    }

    [Fact]
    public void Snapshot_round_trip_through_session_json()
    {
        var doc = new NotepadDocument { Name = "ä 日本.txt", Encoding = TextEncoding.Windows1252, LineEnding = LineEnding.Cr };
        var session = SessionService.Deserialize(SessionService.Serialize(new EditorSession { Documents = [doc.ToSnapshot()] }));
        var copy = NotepadDocument.FromSnapshot(session!.Documents.Single());
        Assert.Equal(doc.Id, copy.Id);
        Assert.Equal(doc.Name, copy.Name);
        Assert.Equal(TextEncoding.Windows1252, copy.Encoding);
        Assert.Equal(LineEnding.Cr, copy.LineEnding);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void FromSnapshot_blank_name_becomes_untitled(string? name)
    {
        Assert.Equal(NotepadDocument.UntitledName, NotepadDocument.FromSnapshot(new DocumentSnapshot { Id = "x", Name = name! }).Name);
    }

    [Fact]
    public void FromSnapshot_repairs_undefined_enums()
    {
        var doc = NotepadDocument.FromSnapshot(new DocumentSnapshot { Id = "x", Encoding = (TextEncoding)77, LineEnding = (LineEnding)77 });
        Assert.Equal(TextEncoding.Utf8, doc.Encoding);
        Assert.Equal(LineEnding.CrLf, doc.LineEnding);
    }
}

public class SmallModelTests
{
    [Fact]
    public void TextEncoding_display_names()
    {
        Assert.Equal("UTF-8", TextEncoding.Utf8.DisplayName());
        Assert.Equal("UTF-8 with BOM", TextEncoding.Utf8Bom.DisplayName());
        Assert.Equal("UTF-16 LE", TextEncoding.Utf16Le.DisplayName());
        Assert.Equal("UTF-16 BE", TextEncoding.Utf16Be.DisplayName());
        Assert.Equal("ANSI", TextEncoding.Windows1252.DisplayName());
        Assert.Equal("ANSI (Windows-1252)", TextEncoding.Windows1252.Description());
        Assert.Equal("UTF-8", TextEncoding.Utf8.Description());
        Assert.True(TextEncoding.Utf16Be.IsUtf16());
        Assert.False(TextEncoding.Utf8Bom.IsUtf16());
        Assert.Equal(Enum.GetValues<TextEncoding>(), TextEncodingExtensions.All);
    }

    [Fact]
    public void EditorState_selected_length_is_absolute()
    {
        Assert.Equal(3, new EditorState { SelectionStart = 5, SelectionEnd = 2 }.SelectedLength);
        Assert.Equal(0, EditorState.Empty.SelectedLength);
    }

    [Fact]
    public void MenuEntry_flags()
    {
        Assert.False(MenuEntry.Separator.IsInteractive);
        Assert.False(new MenuEntry { Enabled = false }.IsInteractive);
        Assert.True(new MenuEntry { Label = "x" }.IsInteractive);
        Assert.False(new MenuEntry { Children = [] }.HasChildren);
        Assert.True(new MenuEntry { Children = [new MenuEntry()] }.HasChildren);
    }

    [Fact]
    public void EditorStatusStore_only_notifies_on_change()
    {
        var store = new EditorStatusStore();
        var count = 0;
        store.Changed += () => count++;

        store.Update(new EditorState { Line = 2 });
        store.Update(new EditorState { Line = 2 }); // equal record: no event
        Assert.Equal(1, count);
        Assert.Equal(2, store.Current.Line);

        store.Reset();
        Assert.Equal(2, count);
        Assert.Same(EditorState.Empty, store.Current);
    }
}
