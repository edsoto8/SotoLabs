using SotoLabs.Projects.Core.ImportExport;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Tests;

public class CsvTests
{
    // ---------------------------------------------------------------- parser

    [Fact]
    public void Parse_SimpleRows() =>
        Assert.Equal([["a", "b", "c"], ["1", "2", "3"]], Csv.Parse("a,b,c\n1,2,3"));

    [Fact]
    public void Parse_QuotedCommasQuotesAndLineBreaks()
    {
        var rows = Csv.Parse("\"a,b\",\"say \"\"hi\"\"\",\"line1\r\nline2\nline3\"\r\nx,,\"\"");
        Assert.Equal(2, rows.Count);
        Assert.Equal(["a,b", "say \"hi\"", "line1\r\nline2\nline3"], rows[0]);
        Assert.Equal(["x", "", ""], rows[1]);
    }

    [Theory]
    [InlineData("a,b\r\nc,d")]
    [InlineData("a,b\nc,d")]
    [InlineData("a,b\rc,d")]
    [InlineData("a,b\r\nc,d\r\n")]
    [InlineData("a,b\nc,d\n")]
    [InlineData("\uFEFFa,b\r\nc,d")]
    public void Parse_LineEndingsBomAndTrailingNewline(string text) =>
        Assert.Equal([["a", "b"], ["c", "d"]], Csv.Parse(text));

    [Fact]
    public void Parse_UnicodeAndEmptyFields()
    {
        var rows = Csv.Parse("名前,émoji 🎉,\n,,\nÜber,\"👩‍💻, dev\",z");
        Assert.Equal(["名前", "émoji 🎉", ""], rows[0]);
        Assert.Equal(["", "", ""], rows[1]);
        Assert.Equal(["Über", "👩‍💻, dev", "z"], rows[2]);
    }

    [Fact]
    public void Parse_RaggedRowsKeepTheirLength()
    {
        var rows = Csv.Parse("a,b,c\n1\n1,2,3,4");
        Assert.Equal([3, 1, 4], rows.Select(r => r.Length));
    }

    [Fact]
    public void Parse_EdgeCases()
    {
        Assert.Empty(Csv.Parse(""));
        Assert.Empty(Csv.Parse(null));
        Assert.Empty(Csv.Parse("\uFEFF"));
        Assert.Equal([[""]], Csv.Parse("\"\""));
        Assert.Equal([["a"], [""], ["b"]], Csv.Parse("a\n\nb"));
        Assert.Equal([["unterminated\nquote"]], Csv.Parse("\"unterminated\nquote"));
        Assert.Equal([["ab\"c"]], Csv.Parse("ab\"c")); // stray quote kept
        Assert.Equal([["a", ""]], Csv.Parse("a,"));
    }

    // ---------------------------------------------------------------- writer

    [Fact]
    public void Write_QuotesOnlyWhenNeeded()
    {
        var csv = Csv.Write([["plain", "with,comma", "with \"quote\"", "multi\nline", " padded", ""]], protectFormulas: false);
        Assert.Equal("plain,\"with,comma\",\"with \"\"quote\"\"\",\"multi\nline\",\" padded\",\r\n", csv);
    }

    [Fact]
    public void Write_ThenParse_RoundTrips()
    {
        string[][] rows =
        [
            ["Title", "Description", "Notes"],
            ["a,b", "say \"hi\"", "line1\r\nline2"],
            ["", "  spaced  ", "名前 🎉"],
            ["=SUM(A1)", "-5", "@x"],
        ];
        var parsed = Csv.Parse(Csv.Write(rows, protectFormulas: false));
        Assert.Equal(rows, parsed);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\")", "'=HYPERLINK(\"http://evil\")")]
    [InlineData("+1+2", "'+1+2")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(1)", "'@SUM(1)")]
    [InlineData("\tx", "'\tx")]
    [InlineData("\rx", "'\rx")]
    [InlineData("safe", "safe")]
    [InlineData("a=b", "a=b")]
    [InlineData("", "")]
    public void Write_GuardsAgainstFormulaInjection(string cell, string expected)
    {
        var parsed = Csv.Parse(Csv.Write([[cell, "x"]]));
        Assert.Equal(expected, parsed[0][0]);
        Assert.Equal(cell, Csv.UnprotectFormula(parsed[0][0]));
    }

    // ---------------------------------------------------------------- export

    [Fact]
    public void Export_HasStandardColumnsAndCustomFields()
    {
        var app = SampleData.RichApp();
        var rows = Csv.Parse(CsvExport.Board(app.Store, app.Board.Id));
        Assert.Equal(
            ["Number", "Title", "Description", "List", "Labels", "Priority", "Start date", "Due date", "Due time",
             "Complete", "Completed at", "Subtasks done", "Subtasks total", "Checklist done", "Checklist total", "Attachments", "Comments",
             "Created", "Updated", "Archived", "Points", "Env", "Flag"],
            rows[0]);
        // Archived cards and cards on archived lists are left out by default.
        Assert.Equal(["Weekly review", "Fix login", "Ship it"], rows.Skip(1).Select(r => r[1]));

        var fix = rows.First(r => r[1] == "Fix login");
        Assert.Equal("1", fix[0]);
        Assert.Equal("Users **cannot** log in.\n\n- step 1\n- step 2", fix[2]);
        Assert.Equal("To Do", fix[3]);
        Assert.Equal("Bug; Feature", fix[4]);
        Assert.Equal("High", fix[5]);
        Assert.Equal("2026-03-09", fix[6]);
        Assert.Equal("2026-03-20", fix[7]);
        Assert.Equal("14:30", fix[8]);
        Assert.Equal("no", fix[9]);
        Assert.Equal("", fix[10]);
        Assert.Equal(["0", "0", "1", "2", "2", "1"], fix[11..17]);
        Assert.Equal("2026-03-10T09:00:00+00:00", fix[17]);
        Assert.Equal("no", fix[19]);
        Assert.Equal(["5", "Prod", "true"], fix[20..]);

        var ship = rows.First(r => r[1] == "Ship it");
        Assert.Equal("yes", ship[9]);
        Assert.Equal("2026-03-10T09:00:00+00:00", ship[10]);
        Assert.Equal("", ship[5]);
    }

    [Fact]
    public void Export_IncludeArchived()
    {
        var app = SampleData.RichApp();
        var rows = Csv.Parse(CsvExport.Board(app.Store, app.Board.Id, includeArchived: true));
        Assert.Equal(6, rows.Count);
        Assert.Equal("yes", rows.First(r => r[1] == "Old idea")[19]);
        Assert.Equal("yes", rows.First(r => r[1] == "Parked card")[19]);
    }

    [Fact]
    public void Export_ProtectsFormulaCells()
    {
        var app = new TestApp();
        app.Cards.Create(app.List("To Do").Id, "=cmd|' /C calc'!A0");
        var rows = Csv.Parse(CsvExport.Board(app.Store, app.Board.Id));
        Assert.Equal("'=cmd|' /C calc'!A0", rows[1][1]);
    }

    // ---------------------------------------------------------------- mapping guess

    [Fact]
    public void Guess_RecognizesOwnExportHeaders()
    {
        var header = CsvExport.StandardColumns.ToArray();
        var m = CsvMapping.Guess(header);
        Assert.Equal(1, m.Title);
        Assert.Equal(2, m.Description);
        Assert.Equal(3, m.List);
        Assert.Equal(4, m.Labels);
        Assert.Equal(5, m.Priority);
        Assert.Equal(6, m.StartDate);
        Assert.Equal(7, m.DueDate);
        Assert.Equal(8, m.DueTime);
        Assert.Equal(9, m.Complete);
        Assert.True(m.HasHeader);
    }

    [Fact]
    public void Guess_RecognizesSynonymsCaseInsensitively()
    {
        var m = CsvMapping.Guess(["ID", "NAME", "Status", "due", "Tags", "notes", "Done?", "Unrelated"]);
        Assert.Equal(1, m.Title);
        Assert.Equal(2, m.List);
        Assert.Equal(3, m.DueDate);
        Assert.Equal(4, m.Labels);
        Assert.Equal(5, m.Description);
        Assert.Equal(6, m.Complete);
        Assert.Equal(-1, m.Priority);
        Assert.Equal(-1, m.StartDate);
        Assert.Equal(-1, m.DueTime);
    }

    [Fact]
    public void Guess_PrefersTitleOverName_AndNeverReusesAColumn()
    {
        var m = CsvMapping.Guess(["Name", "Title", "Due date", "Due"]);
        Assert.Equal(1, m.Title);
        Assert.Equal(2, m.DueDate);
        Assert.False(CsvMapping.Guess(["foo", "bar"]).IsValid);
    }

    // ---------------------------------------------------------------- import

    [Fact]
    public void Import_CreatesCardsListsAndLabels()
    {
        var app = new TestApp();
        var labelsBefore = app.Board.Labels.Count;
        var rows = Csv.Parse("""
            Title,Notes,Status,Tags,Priority,Start,Due,Time,Done
            Write spec,"Multi
            line",To Do,bug; NewTag,high,2026-03-01,2026-03-20,14:30,no
            Deploy,,Shipped,"NewTag;Other",URGENT,,03/25/2026,,yes
            ,orphan description,To Do,,,,,,
            No list card,,,,3,,2026-04-01 09:15,,x
            ,,,,,,,,
            Bad values,,To Do,,whatever,not a date,nope,25:99,maybe
            """);
        var mapping = CsvMapping.Guess(rows[0]);

        var result = CsvImport.Import(app.Store, app.Board.Id, rows, mapping, app.List("Backlog").Id);

        Assert.Equal(4, result.Created);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(["Shipped"], result.CreatedLists);
        Assert.Equal(["NewTag", "Other"], result.CreatedLabels);
        Assert.Equal(labelsBefore + 2, app.Board.Labels.Count);
        Assert.NotEqual(app.Board.Labels.First(l => l.Name == "NewTag").Color, app.Board.Labels.First(l => l.Name == "Other").Color);
        Assert.Equal(4, result.Warnings.Count); // priority, start, due, due time without date

        var spec = app.Store.CardsIn(app.List("To Do").Id).First(c => c.Title == "Write spec");
        Assert.Equal("Multi\nline", spec.Description);
        Assert.Equal(["Bug", "NewTag"], spec.LabelIds.Select(id => app.Board.FindLabel(id)!.Name));
        Assert.Equal(Priority.High, spec.Priority);
        Assert.Equal(new DateOnly(2026, 3, 1), spec.StartDate);
        Assert.Equal(new DateOnly(2026, 3, 20), spec.DueDate);
        Assert.Equal(new TimeOnly(14, 30), spec.DueTime);
        Assert.False(spec.IsComplete);

        var shipped = app.Store.ActiveListsOf(app.Board.Id).First(l => l.Name == "Shipped");
        Assert.Equal("Shipped", app.Store.ActiveListsOf(app.Board.Id)[^1].Name);
        var deploy = Assert.Single(app.Store.CardsIn(shipped.Id));
        Assert.Equal(Priority.Critical, deploy.Priority);
        Assert.Equal(new DateOnly(2026, 3, 25), deploy.DueDate);
        Assert.True(deploy.IsComplete);
        Assert.NotNull(deploy.CompletedAt);

        var noList = Assert.Single(app.Store.CardsIn(app.List("Backlog").Id));
        Assert.Equal("No list card", noList.Title);
        Assert.Equal(Priority.High, noList.Priority);
        Assert.Equal(new TimeOnly(9, 15), noList.DueTime);
        Assert.True(noList.IsComplete);

        var bad = app.Store.CardsIn(app.List("To Do").Id).First(c => c.Title == "Bad values");
        Assert.Equal(Priority.None, bad.Priority);
        Assert.Null(bad.DueDate);
        Assert.False(bad.IsComplete);

        Assert.Equal([1, 2, 3, 4], app.Store.CardsOf(app.Board.Id).Select(c => c.Number).Order());
    }

    [Fact]
    public void Import_IsOneUndoStep()
    {
        var app = new TestApp();
        var rows = Csv.Parse("Title,List\nA,New list\nB,To Do");
        CsvImport.Import(app.Store, app.Board.Id, rows, CsvMapping.Guess(rows[0]), app.List("Backlog").Id);
        Assert.Equal(2, app.Store.CardsOf(app.Board.Id).Count);
        Assert.Equal("Import CSV", app.Store.UndoLabel);
        app.Store.Undo();
        Assert.Empty(app.Store.CardsOf(app.Board.Id));
        Assert.Equal(5, app.Store.ActiveListsOf(app.Board.Id).Count);
    }

    [Fact]
    public void Import_WithoutHeader_UsesExplicitMapping()
    {
        var app = new TestApp();
        var rows = Csv.Parse("x;ignored,First\ny,Second\n");
        var mapping = new CsvMapping { HasHeader = false, Title = 1 };
        var result = CsvImport.Import(app.Store, app.Board.Id, rows, mapping, app.List("To Do").Id);
        Assert.Equal(2, result.Created);
        Assert.Equal(["First", "Second"], app.Titles(app.List("To Do")));
    }

    [Fact]
    public void Import_AppendsAfterExistingCards()
    {
        var app = new TestApp();
        app.Cards.Create(app.List("To Do").Id, "Existing");
        var rows = Csv.Parse("Title\nNew 1\nNew 2");
        CsvImport.Import(app.Store, app.Board.Id, rows, CsvMapping.Guess(rows[0]), app.List("To Do").Id);
        Assert.Equal(["Existing", "New 1", "New 2"], app.Titles(app.List("To Do")));
    }

    [Fact]
    public void Import_RejectsBadArguments()
    {
        var app = new TestApp();
        var rows = Csv.Parse("Title\nA");
        Assert.Throws<ArgumentException>(() => CsvImport.Import(app.Store, app.Board.Id, rows, new CsvMapping(), app.List("To Do").Id));
        Assert.Throws<ArgumentException>(() => CsvImport.Import(app.Store, "nope", rows, CsvMapping.Guess(rows[0]), app.List("To Do").Id));
        Assert.Throws<ArgumentException>(() => CsvImport.Import(app.Store, app.Board.Id, rows, CsvMapping.Guess(rows[0]), "nope"));
    }

    [Fact]
    public void ExportThenImport_RoundTripsCards()
    {
        var source = SampleData.RichApp();
        source.Cards.Create(source.List("To Do").Id, "-negative start");
        var rows = Csv.Parse(CsvExport.Board(source.Store, source.Board.Id));

        var target = new TestApp();
        var result = CsvImport.Import(target.Store, target.Board.Id, rows, CsvMapping.Guess(rows[0]), target.List("Backlog").Id);

        Assert.Equal(4, result.Created);
        Assert.Empty(result.CreatedLists);
        var fix = target.Store.CardsOf(target.Board.Id).First(c => c.Title == "Fix login");
        Assert.Equal("To Do", target.Store.FindList(fix.ListId)!.Name);
        Assert.Equal(["Bug", "Feature"], fix.LabelIds.Select(id => target.Board.FindLabel(id)!.Name));
        Assert.Equal(Priority.High, fix.Priority);
        Assert.Equal(new DateOnly(2026, 3, 20), fix.DueDate);
        Assert.Equal(new TimeOnly(14, 30), fix.DueTime);
        Assert.Equal("Users **cannot** log in.\n\n- step 1\n- step 2", fix.Description);
        Assert.Contains(target.Store.CardsOf(target.Board.Id), c => c.Title == "-negative start");
        Assert.True(target.Store.CardsOf(target.Board.Id).First(c => c.Title == "Ship it").IsComplete);
    }
}
