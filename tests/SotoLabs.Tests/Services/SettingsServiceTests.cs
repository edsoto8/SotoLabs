using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class SettingsServiceTests
{
    private static void AssertDefaults(NotepadSettings s)
    {
        var d = new NotepadSettings();
        Assert.Equal(SettingsService.Serialize(d), SettingsService.Serialize(s));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("\"string\"")]
    [InlineData("{\"zoomPercent\":\"abc\"}")]
    [InlineData("{\"theme\":\"Purple\"}")]
    [InlineData("{\"zoomPercent\":1e40}")]
    public void Parse_missing_or_corrupt_json_gives_defaults(string? json)
    {
        AssertDefaults(SettingsService.Parse(json));
    }

    [Fact]
    public void Parse_empty_object_gives_defaults()
    {
        AssertDefaults(SettingsService.Parse("{}"));
    }

    [Fact]
    public void Serialize_parse_round_trip()
    {
        var settings = new NotepadSettings
        {
            Theme = ThemeMode.Dark,
            FontFamily = "Menlo",
            FontStyle = FontStyleOption.BoldItalic,
            FontSize = 14,
            ZoomPercent = 150,
            WordWrap = false,
            SpellCheck = false,
            AutoCorrect = true,
            ShowStatusBar = false,
            TabWidth = 4,
            DefaultEncoding = TextEncoding.Utf16Be,
            DefaultLineEnding = LineEnding.Lf,
            Startup = StartupBehavior.NewDocument,
            OpenFilesIn = OpenFilesIn.NewWindow,
            SessionRecovery = false,
        };

        var json = SettingsService.Serialize(settings);
        Assert.Equal(json, SettingsService.Serialize(SettingsService.Parse(json)));
    }

    [Fact]
    public void Serialize_uses_camel_case_and_enum_names()
    {
        var json = SettingsService.Serialize(new NotepadSettings { Theme = ThemeMode.Dark, DefaultEncoding = TextEncoding.Windows1252 });
        Assert.Contains("\"theme\":\"Dark\"", json);
        Assert.Contains("\"defaultEncoding\":\"Windows1252\"", json);
        Assert.Contains("\"zoomPercent\":100", json);
    }

    [Fact]
    public void Parse_clamps_out_of_range_values()
    {
        var s = SettingsService.Parse("{\"zoomPercent\":9999,\"fontSize\":1,\"tabWidth\":0,\"fontFamily\":\"Comic Sans MS\"}");
        Assert.Equal(NotepadSettings.MaxZoom, s.ZoomPercent);
        Assert.Equal(NotepadSettings.MinFontSize, s.FontSize);
        Assert.Equal(1, s.TabWidth);
        Assert.Equal("Consolas", s.FontFamily);
    }

    [Fact]
    public void Parse_repairs_undefined_numeric_enums_and_null_strings()
    {
        var s = SettingsService.Parse("{\"theme\":99,\"fontStyle\":-1,\"defaultEncoding\":42,\"defaultLineEnding\":7,\"startup\":5,\"openFilesIn\":9,\"fontFamily\":null}");
        Assert.Equal(ThemeMode.System, s.Theme);
        Assert.Equal(FontStyleOption.Regular, s.FontStyle);
        Assert.Equal(TextEncoding.Utf8, s.DefaultEncoding);
        Assert.Equal(LineEnding.CrLf, s.DefaultLineEnding);
        Assert.Equal(StartupBehavior.RestoreSession, s.Startup);
        Assert.Equal(OpenFilesIn.NewTab, s.OpenFilesIn);
        Assert.Equal("Consolas", s.FontFamily);
    }

    [Fact]
    public void Parse_keeps_valid_values_and_ignores_unknown_properties()
    {
        var s = SettingsService.Parse("{\"theme\":\"Light\",\"zoomPercent\":25,\"futureSetting\":{\"x\":1},\"wordWrap\":false}");
        Assert.Equal(ThemeMode.Light, s.Theme);
        Assert.Equal(25, s.ZoomPercent);
        Assert.False(s.WordWrap);
    }
}
