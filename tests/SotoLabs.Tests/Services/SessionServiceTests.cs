using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class SessionServiceTests
{
    private static EditorSession Sample() => new()
    {
        ActiveDocumentId = "b",
        Documents =
        [
            new DocumentSnapshot { Id = "a", Name = "a.txt", Encoding = TextEncoding.Utf16Le, OmitBom = true, LineEnding = LineEnding.Cr, TextModified = true, FileLastModified = 1234567890123 },
            new DocumentSnapshot { Id = "b", Name = "Untitled", IsUntitled = true, HasMixedLineEndings = true, HasDecodingErrors = true },
        ],
        ClosedDocuments = [new DocumentSnapshot { Id = "c", Name = "closed.md", ClosedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) }],
        SavedAt = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero),
    };

    [Fact]
    public void Serialize_deserialize_round_trip()
    {
        var json = SessionService.Serialize(Sample());
        var session = SessionService.Deserialize(json);

        Assert.NotNull(session);
        Assert.Equal(json, SessionService.Serialize(session));
        Assert.Equal("b", session.ActiveDocumentId);
        Assert.Equal(TextEncoding.Utf16Le, session.Documents[0].Encoding);
        Assert.True(session.Documents[0].OmitBom);
        Assert.Equal(LineEnding.Cr, session.Documents[0].LineEnding);
        Assert.Equal(1234567890123, session.Documents[0].FileLastModified);
        Assert.Equal("c", session.ClosedDocuments.Single().Id);
    }

    [Fact]
    public void Serialize_stores_enums_by_name()
    {
        var json = SessionService.Serialize(Sample());
        Assert.Contains("\"encoding\":\"Utf16Le\"", json);
        Assert.Contains("\"lineEnding\":\"Cr\"", json);
        Assert.Contains("\"schemaVersion\":1", json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("null")]
    [InlineData("{corrupt")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"documents\":[{\"id\":\"a\",\"encoding\":\"Klingon\"}]}")]
    public void Deserialize_corrupt_returns_null(string? json)
    {
        Assert.Null(SessionService.Deserialize(json));
    }

    [Fact]
    public void Deserialize_future_schema_version_returns_null()
    {
        var json = SessionService.Serialize(new EditorSession { SchemaVersion = EditorSession.CurrentSchemaVersion + 1 });
        Assert.Null(SessionService.Deserialize(json));
    }

    [Fact]
    public void Deserialize_current_or_older_schema_version_is_accepted()
    {
        Assert.NotNull(SessionService.Deserialize("{\"schemaVersion\":1}"));
        Assert.NotNull(SessionService.Deserialize("{\"schemaVersion\":0}"));
        Assert.NotNull(SessionService.Deserialize("{}"));
    }

    [Fact]
    public void Deserialize_removes_duplicate_and_empty_ids()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "documents": [
                { "id": "a", "name": "first" },
                { "id": "", "name": "empty" },
                { "id": "b", "name": "b" },
                { "id": "a", "name": "second" },
                { "name": "missing id" }
              ],
              "closedDocuments": [
                { "id": "x", "name": "x1" },
                { "id": "x", "name": "x2" },
                { "id": "", "name": "" }
              ]
            }
            """;
        var session = SessionService.Deserialize(json);

        Assert.NotNull(session);
        Assert.Equal(["a", "b"], session.Documents.Select(d => d.Id));
        Assert.Equal("first", session.Documents[0].Name);
        Assert.Equal(["x"], session.ClosedDocuments.Select(d => d.Id));
        Assert.Equal("x1", session.ClosedDocuments[0].Name);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":1,\"documents\":null}")]
    [InlineData("{\"schemaVersion\":1,\"closedDocuments\":null}")]
    [InlineData("{\"schemaVersion\":1,\"documents\":[null,{\"id\":\"a\"}]}")]
    public void Deserialize_null_lists_or_elements_do_not_throw(string json)
    {
        var exception = Record.Exception(() => SessionService.Deserialize(json));
        Assert.Null(exception);
    }
}
