using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Preview;

public class CsvPreviewParserTests
{
    [Fact]
    public void Parses_header_and_rows()
    {
        var t = CsvPreviewParser.Parse("id,name\n1,Ada\n2,Grace\n");
        Assert.Equal(["id", "name"], t.Headers);
        Assert.Equal(2, t.RowCount);
        Assert.Equal(["2", "Grace"], t.Rows[1]);
        Assert.Equal(',', t.Delimiter);
        Assert.False(t.Truncated);
    }

    [Fact]
    public void Quoted_fields_keep_delimiters_and_line_breaks()
    {
        var t = CsvPreviewParser.Parse("a,b\n\"x, y\",\"line1\nline2\"\n");
        Assert.Single(t.Rows);
        Assert.Equal("x, y", t.Rows[0][0]);
        Assert.Equal("line1\nline2", t.Rows[0][1]);
    }

    [Fact]
    public void Escaped_quotes_are_unescaped()
    {
        var t = CsvPreviewParser.Parse("q\n\"He said \"\"hi\"\"\"\n");
        Assert.Equal("He said \"hi\"", t.Rows[0][0]);
    }

    [Fact]
    public void Handles_crlf_and_cr_line_endings()
    {
        Assert.Equal(2, CsvPreviewParser.Parse("a,b\r\n1,2\r\n3,4\r\n").RowCount);
        Assert.Equal(2, CsvPreviewParser.Parse("a,b\r1,2\r3,4").RowCount);
    }

    [Fact]
    public void Strips_utf8_bom()
    {
        var t = CsvPreviewParser.Parse("\uFEFFid,name\n1,x");
        Assert.Equal("id", t.Headers[0]);
    }

    [Theory]
    [InlineData("a;b;c\n1;2;3\n4;5;6", ';')]
    [InlineData("a\tb\tc\n1\t2\t3", '\t')]
    [InlineData("a|b\n1|2\n3|4", '|')]
    [InlineData("a,b\n1,2", ',')]
    [InlineData("single column\nvalue", ',')]
    public void Sniffs_delimiter(string text, char expected) => Assert.Equal(expected, CsvPreviewParser.Sniff(text));

    [Fact]
    public void Sniffing_ignores_delimiters_inside_quotes()
    {
        // Commas only appear inside quotes; semicolons are the real separator.
        Assert.Equal(';', CsvPreviewParser.Sniff("\"a,b\";\"c,d\"\n\"1,2\";\"3,4\""));
    }

    [Fact]
    public void Tsv_extension_forces_tab()
    {
        var t = CsvPreviewParser.Parse("a,b\tc\n1,2\t3", extension: "tsv");
        Assert.Equal('\t', t.Delimiter);
        Assert.Equal(["a,b", "c"], t.Headers);
    }

    [Fact]
    public void Ragged_rows_are_padded_with_generated_headers()
    {
        var t = CsvPreviewParser.Parse("a,b\n1,2,3,4\n5\n");
        Assert.Equal(4, t.ColumnCount);
        Assert.Equal(["a", "b", "Column 3", "Column 4"], t.Headers);
        Assert.Single(t.Rows[1]);
    }

    [Fact]
    public void Empty_header_cells_get_names()
    {
        var t = CsvPreviewParser.Parse(",b\n1,2");
        Assert.Equal("Column 1", t.Headers[0]);
    }

    [Fact]
    public void Stops_after_max_rows_and_reports_truncation()
    {
        var text = "n\n" + string.Join("\n", Enumerable.Range(1, 100));
        var t = CsvPreviewParser.Parse(text, maxRows: 10);
        Assert.Equal(10, t.RowCount);
        Assert.True(t.Truncated);
        Assert.Equal("10", t.Rows[^1][0]);
    }

    [Fact]
    public void Exactly_max_rows_is_not_truncated()
    {
        var t = CsvPreviewParser.Parse("n\n1\n2\n3\n", maxRows: 3);
        Assert.Equal(3, t.RowCount);
        Assert.False(t.Truncated);
    }

    [Fact]
    public void Blank_lines_are_skipped()
    {
        var t = CsvPreviewParser.Parse("a\n\n1\n\n2\n");
        Assert.Equal(2, t.RowCount);
    }

    [Fact]
    public void Empty_input_gives_empty_table()
    {
        var t = CsvPreviewParser.Parse("");
        Assert.Empty(t.Headers);
        Assert.Empty(t.Rows);
        Assert.Equal(0, t.ColumnCount);
    }

    [Fact]
    public void Unterminated_quote_does_not_throw()
    {
        var t = CsvPreviewParser.Parse("a,b\n\"open,2\n3,4");
        Assert.Single(t.Rows);
        Assert.Equal("open,2\n3,4", t.Rows[0][0]);
    }

    [Fact]
    public void Trailing_empty_field_is_kept()
    {
        var t = CsvPreviewParser.Parse("a,b\n1,\n");
        Assert.Equal(["1", ""], t.Rows[0]);
    }

    [Theory]
    [InlineData(',', "Comma")]
    [InlineData(';', "Semicolon")]
    [InlineData('\t', "Tab")]
    [InlineData('|', "Pipe")]
    public void Names_delimiters(char d, string name) => Assert.Equal(name, new CsvTable { Delimiter = d }.DelimiterName);
}
