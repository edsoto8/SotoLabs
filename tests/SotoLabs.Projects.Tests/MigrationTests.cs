using System.Text.Json.Nodes;
using SotoLabs.Projects.Core.ImportExport;

namespace SotoLabs.Projects.Tests;

public class MigrationTests
{
    private static JsonObject Doc(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void CurrentVersion_PassesThroughUnchanged()
    {
        var result = DataMigrator.Default.Migrate(Doc("{\"schemaVersion\":1,\"a\":2}"));
        Assert.True(result.Succeeded);
        Assert.Equal(1, result.OriginalVersion);
        Assert.Equal(2, (int?)result.Document!["a"]);
    }

    [Fact]
    public void MissingVersion_IsTreatedAsOne()
    {
        var result = DataMigrator.Default.Migrate(Doc("{}"));
        Assert.True(result.Succeeded);
        Assert.Equal(1, result.OriginalVersion);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":2}", "newer version")]
    [InlineData("{\"schemaVersion\":1000}", "newer version")]
    [InlineData("{\"schemaVersion\":0}", "not supported")]
    [InlineData("{\"schemaVersion\":1.5}", "whole number")]
    [InlineData("{\"schemaVersion\":\"abc\"}", "whole number")]
    [InlineData("{\"schemaVersion\":[1]}", "whole number")]
    public void BadVersions_AreErrors(string json, string message)
    {
        var result = DataMigrator.Default.Migrate(Doc(json));
        Assert.False(result.Succeeded);
        Assert.Contains(message, result.Error);
    }

    [Fact]
    public void QuotedVersion_IsAccepted()
    {
        Assert.True(DataMigrator.Default.Migrate(Doc("{\"schemaVersion\":\"1\"}")).Succeeded);
    }

    [Fact]
    public void Pipeline_RunsStepsInOrder()
    {
        var ran = new List<int>();
        var migrator = new DataMigrator(
        [
            // Deliberately out of order: steps are looked up by From.
            new MigrationStep(2, doc => { ran.Add(2); doc["v3"] = true; return doc; }),
            new MigrationStep(1, doc =>
            {
                ran.Add(1);
                // A "v1 → v2" change: cards were renamed from "tasks".
                if (doc["tasks"] is { } tasks)
                {
                    doc.Remove("tasks");
                    doc["cards"] = tasks;
                }
                return doc;
            }),
        ], targetVersion: 3);

        var result = migrator.Migrate(Doc("{\"schemaVersion\":1,\"tasks\":[1,2]}"));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal([1, 2], ran);
        Assert.Equal(1, result.OriginalVersion);
        Assert.Equal(3, (int?)result.Document!["schemaVersion"]);
        Assert.Equal(2, result.Document["cards"]!.AsArray().Count);
        Assert.Null(result.Document["tasks"]);
        Assert.True((bool?)result.Document["v3"]);

        ran.Clear();
        Assert.True(migrator.Migrate(Doc("{\"schemaVersion\":2}")).Succeeded);
        Assert.Equal([2], ran);
    }

    [Fact]
    public void MissingOrFailingSteps_AreErrors()
    {
        var gap = new DataMigrator([new MigrationStep(2, d => d)], targetVersion: 3);
        Assert.Contains("no upgrade from schema version 1", gap.Migrate(Doc("{}")).Error);

        var failing = new DataMigrator([new MigrationStep(1, _ => throw new InvalidOperationException("boom"))], targetVersion: 2);
        var result = failing.Migrate(Doc("{}"));
        Assert.False(result.Succeeded);
        Assert.Contains("boom", result.Error);
    }

    [Fact]
    public void Preview_RunsTheMigratorBeforeReading()
    {
        var app = SampleData.RichApp();
        // Pretend the current schema is 2 and version 1 called the cards array "tasks".
        var root = JsonNode.Parse(ExportService.ExportBoard(app.Store, app.Board.Id))!.AsObject();
        var cards = root["cards"]!;
        root.Remove("cards");
        root["tasks"] = cards;
        var migrator = new DataMigrator([new MigrationStep(1, doc =>
        {
            var tasks = doc["tasks"];
            doc.Remove("tasks");
            doc["cards"] = tasks;
            return doc;
        })], targetVersion: 2);

        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc, migrator);

        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        Assert.Equal(1, preview.SchemaVersion);
        Assert.Equal(5, preview.CardCount);

        // The same file with the default migrator simply has no cards.
        Assert.Equal(0, ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc).CardCount);
    }
}
