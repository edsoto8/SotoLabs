using System.Text.Json.Nodes;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>One schema upgrade: turns a document of version <see cref="From"/> into version <c>From + 1</c>.</summary>
public sealed record MigrationStep(int From, Func<JsonObject, JsonObject> Apply);

/// <summary>The outcome of <see cref="DataMigrator.Migrate"/>: the upgraded document, or an error.</summary>
public sealed record MigrationResult(JsonObject? Document, int OriginalVersion, string? Error)
{
    public bool Succeeded => Error is null && Document is not null;
}

/// <summary>
/// Upgrades export documents to the current schema before they are deserialized. Steps run in order,
/// each raising the version by one, so a future change only adds a step (for example
/// <c>new MigrationStep(1, MigrateV1ToV2)</c>) and bumps <see cref="CurrentVersion"/>.
/// A missing <c>schemaVersion</c> is treated as 1; a version newer than the app's is rejected.
/// </summary>
public sealed class DataMigrator
{
    public const int CurrentVersion = 1;

    /// <summary>The app's migrations, in order. Empty while the schema is at version 1.</summary>
    internal static readonly IReadOnlyList<MigrationStep> Steps = [];

    public static DataMigrator Default { get; } = new(Steps, CurrentVersion);

    private readonly IReadOnlyList<MigrationStep> steps;

    /// <summary>Tests use this to run the pipeline with fake steps and a higher current version.</summary>
    internal DataMigrator(IReadOnlyList<MigrationStep> steps, int targetVersion)
    {
        this.steps = steps;
        TargetVersion = targetVersion;
    }

    /// <summary>The version documents are upgraded to.</summary>
    public int TargetVersion { get; }

    /// <summary>Reads <c>schemaVersion</c> and applies every step needed. Never throws.</summary>
    public MigrationResult Migrate(JsonObject document)
    {
        int version;
        var node = document["schemaVersion"];
        if (node is null)
        {
            version = 1;
        }
        else if (node is JsonValue value && TryGetInt(value, out var parsed))
        {
            version = parsed;
        }
        else
        {
            return new MigrationResult(null, 0, "The file's schema version is not a whole number.");
        }

        if (version > TargetVersion)
            return new MigrationResult(null, version,
                $"This file was made by a newer version of the app (schema version {version}; this app reads up to {TargetVersion}). Update the app and try again.");
        if (version < 1)
            return new MigrationResult(null, version, $"Schema version {version} is not supported.");

        var current = document;
        for (var v = version; v < TargetVersion; v++)
        {
            var step = steps.FirstOrDefault(s => s.From == v);
            if (step is null)
                return new MigrationResult(null, version, $"There is no upgrade from schema version {v}.");
            try
            {
                current = step.Apply(current) ?? throw new InvalidOperationException("The upgrade returned nothing.");
            }
            catch (Exception ex)
            {
                return new MigrationResult(null, version, $"Upgrading the file from schema version {v} failed: {ex.Message}");
            }
            current["schemaVersion"] = v + 1;
        }
        return new MigrationResult(current, version, null);
    }

    private static bool TryGetInt(JsonValue value, out int result)
    {
        result = 0;
        if (value.TryGetValue<int>(out result)) return true;
        if (value.TryGetValue<double>(out var d) && d == Math.Floor(d) && d is >= int.MinValue and <= int.MaxValue)
        {
            result = (int)d;
            return true;
        }
        // Accept "1" as a string too: hand-edited files sometimes quote it.
        return value.TryGetValue<string>(out var s) && int.TryParse(s, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out result);
    }
}
