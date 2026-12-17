namespace SotoLabs.BlogBuilder;

/// <summary>
/// Makes the output folder hold exactly the generated files: unchanged files are left alone (so incremental
/// builds stay quiet), changed ones rewritten, and anything else deleted, including a draft's files from an
/// earlier preview build. Nothing else is ever written there: the whole folder is published as is.
/// </summary>
internal static class OutputSync
{
    /// <summary>The only entries a generated folder has; anything else means it is not ours to empty.</summary>
    public static readonly IReadOnlySet<string> OwnEntries = new HashSet<string>(["index.json", "posts", "assets"], StringComparer.Ordinal);

    /// <summary>Marker written by earlier versions of the tool; removed on sight (it must not be published).</summary>
    private const string LegacyMarker = ".blogbuilder";

    public sealed record Changes(int Written, int Deleted);

    public static Changes Sync(string outputDirectory, IReadOnlyDictionary<string, byte[]> files)
    {
        outputDirectory = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(outputDirectory))
        {
            var foreign = Directory.EnumerateFileSystemEntries(outputDirectory).Select(Path.GetFileName)
                .FirstOrDefault(name => !OwnEntries.Contains(name!) && name != LegacyMarker);
            if (foreign is not null)
            {
                throw new InvalidOperationException(
                    $"{outputDirectory} contains '{foreign}', so it was not created by the blog builder; refusing to replace its contents.");
            }
        }

        Directory.CreateDirectory(outputDirectory);

        var written = 0;
        foreach (var (relative, bytes) in files)
        {
            var path = Path.Combine(outputDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            written++;
        }

        var wanted = new HashSet<string>(files.Keys.Select(k => Path.Combine(outputDirectory, k.Replace('/', Path.DirectorySeparatorChar))), StringComparer.Ordinal);
        var deleted = 0;
        foreach (var path in Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories).ToList())
        {
            if (wanted.Contains(path)) continue;
            File.Delete(path);
            deleted++;
        }
        foreach (var directory in Directory.EnumerateDirectories(outputDirectory, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).ToList())
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }

        return new Changes(written, deleted);
    }
}
