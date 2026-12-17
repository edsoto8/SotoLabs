using System.Runtime.CompilerServices;
using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>
/// A deterministic in-memory <see cref="IReadOnlyFileSystem"/> for unit and component tests.
/// Files are added up front; like the browser provider it offers no way to modify them afterwards
/// through the interface.
/// </summary>
public sealed class InMemoryFileSystem : IReadOnlyFileSystem
{
    private sealed class Node
    {
        public required string Name { get; init; }
        public bool IsDirectory { get; init; }
        public Dictionary<string, Node> Children { get; } = new(StringComparer.Ordinal);
        public string Content { get; set; } = "";
        public byte[]? Bytes { get; set; }
        public long Size { get; set; }
        public long ModifiedMs { get; set; }
        public bool Denied { get; set; }
    }

    private readonly Dictionary<string, Node> roots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DirectoryListing> listings = [];
    private int sequence;

    /// <summary>Number of ListAsync calls (lets tests assert caching).</summary>
    public int ListCalls { get; private set; }

    public List<string> ReleasedOwners { get; } = [];
    public List<string> Downloads { get; } = [];

    public InMemoryFileSystem AddRoot(string rootId)
    {
        roots.TryAdd(rootId, new Node { Name = rootId, IsDirectory = true });
        return this;
    }

    public InMemoryFileSystem AddDirectory(string rootId, string path)
    {
        Ensure(rootId, path);
        return this;
    }

    public InMemoryFileSystem AddFile(string rootId, string path, string content = "", long? modifiedMs = null, long? size = null)
    {
        var parent = Ensure(rootId, EntryPath.Parent(path));
        var name = EntryPath.Name(path);
        parent.Children[name] = new Node
        {
            Name = name,
            Content = content,
            Size = size ?? System.Text.Encoding.UTF8.GetByteCount(content),
            ModifiedMs = modifiedMs ?? 1_700_000_000_000,
        };
        return this;
    }

    public InMemoryFileSystem AddBinary(string rootId, string path, byte[] bytes, long? modifiedMs = null)
    {
        var parent = Ensure(rootId, EntryPath.Parent(path));
        var name = EntryPath.Name(path);
        parent.Children[name] = new Node { Name = name, Bytes = bytes, Size = bytes.Length, ModifiedMs = modifiedMs ?? 1_700_000_000_000 };
        return this;
    }

    /// <summary>Makes a directory unreadable (simulates a permission error inside a location).</summary>
    public InMemoryFileSystem Deny(string rootId, string path)
    {
        Find(rootId, path)!.Denied = true;
        return this;
    }

    public void RemoveRoot(string rootId) => roots.Remove(rootId);

    public void Remove(string rootId, string path)
    {
        var parent = Find(rootId, EntryPath.Parent(path));
        parent?.Children.Remove(EntryPath.Name(path));
    }

    private Node Ensure(string rootId, string path)
    {
        AddRoot(rootId);
        var node = roots[rootId];
        foreach (var segment in EntryPath.Segments(path))
        {
            if (!node.Children.TryGetValue(segment, out var child))
            {
                child = new Node { Name = segment, IsDirectory = true };
                node.Children[segment] = child;
            }

            node = child;
        }

        return node;
    }

    private Node? Find(string rootId, string path)
    {
        if (!roots.TryGetValue(rootId, out var node)) return null;
        if (EntryPath.Normalize(path) != path) return null;
        foreach (var segment in EntryPath.Segments(path))
        {
            if (!node.Children.TryGetValue(segment, out node)) return null;
        }

        return node;
    }

    public Task<DirectoryListing> ListAsync(string rootId, string path, CancellationToken cancellationToken = default)
    {
        ListCalls++;
        if (!roots.ContainsKey(rootId)) return Task.FromResult(DirectoryListing.Failure(rootId, path, FsErrorKind.Unavailable, "Not mounted."));
        var node = Find(rootId, path);
        if (node is null) return Task.FromResult(DirectoryListing.Failure(rootId, path, FsErrorKind.NotFound, "Not found."));
        if (!node.IsDirectory) return Task.FromResult(DirectoryListing.Failure(rootId, path, FsErrorKind.NotADirectory, "Not a folder."));
        if (node.Denied) return Task.FromResult(DirectoryListing.Failure(rootId, path, FsErrorKind.PermissionDenied, "Denied."));
        var token = $"m{++sequence}";
        var listing = new DirectoryListing
        {
            RootId = rootId,
            Path = path,
            Ok = true,
            Token = token,
            Entries = node.Children.Values.Select(c => new FileEntry(rootId, path, c.Name, c.IsDirectory)).ToList(),
        };
        listings[token] = listing;
        return Task.FromResult(listing);
    }

    public Task<bool> LoadMetadataAsync(DirectoryListing listing, int start, int count, CancellationToken cancellationToken = default)
    {
        for (var i = start; i < Math.Min(listing.Entries.Count, start + count); i++)
        {
            var entry = listing.Entries[i];
            if (entry.IsDirectory) continue;
            var node = Find(entry.RootId, entry.Path);
            if (node is null)
            {
                entry.MetadataError = true;
                continue;
            }

            entry.Size = node.Size;
            entry.ModifiedMs = node.ModifiedMs;
        }

        if (start + count >= listing.Entries.Count) listing.MetadataComplete = true;
        return Task.FromResult(true);
    }

    public Task<FileEntry?> StatAsync(string rootId, string path, CancellationToken cancellationToken = default)
    {
        var node = Find(rootId, path);
        if (node is null) return Task.FromResult<FileEntry?>(null);
        var entry = new FileEntry(rootId, EntryPath.Parent(path), path.Length == 0 ? rootId : node.Name, node.IsDirectory);
        if (!node.IsDirectory)
        {
            entry.Size = node.Size;
            entry.ModifiedMs = node.ModifiedMs;
        }

        return Task.FromResult<FileEntry?>(entry);
    }

    public async IAsyncEnumerable<WalkBatch> WalkAsync(string rootId, string path, WalkOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var start = Find(rootId, path);
        if (start is null || !start.IsDirectory)
        {
            yield return new WalkBatch { Done = true, ErrorCount = 1, ErrorPaths = [path] };
            yield break;
        }

        var exclusions = new HashSet<string>(options.Exclusions, StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(Node Node, string Path)>();
        queue.Enqueue((start, path));
        var pending = new List<FileEntry>();
        var errors = new List<string>();
        var empty = new List<string>();
        int dirs = 0, errorCount = 0, excluded = 0, total = 0;
        var truncated = false;
        while (queue.Count > 0 && !truncated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (node, dirPath) = queue.Dequeue();
            if (node.Denied)
            {
                errorCount++;
                errors.Add(dirPath);
                continue;
            }

            dirs++;
            if (node.Children.Count == 0) empty.Add(dirPath);
            foreach (var child in node.Children.Values)
            {
                if (options.MaxEntries > 0 && total >= options.MaxEntries)
                {
                    truncated = true;
                    break;
                }

                var entry = new FileEntry(rootId, dirPath, child.Name, child.IsDirectory);
                if (!child.IsDirectory && options.IncludeMetadata)
                {
                    entry.Size = child.Size;
                    entry.ModifiedMs = child.ModifiedMs;
                }

                pending.Add(entry);
                total++;
                if (child.IsDirectory)
                {
                    if (exclusions.Contains(child.Name)) excluded++;
                    else queue.Enqueue((child, EntryPath.Combine(dirPath, child.Name)));
                }
            }

            if (pending.Count >= options.BatchSize)
            {
                await Task.Yield();
                yield return new WalkBatch
                {
                    Entries = pending, DirectoriesVisited = dirs, ErrorCount = errorCount, ErrorPaths = errors, Excluded = excluded,
                    EmptyDirectories = empty,
                };
                pending = [];
                errors = [];
                empty = [];
            }
        }

        yield return new WalkBatch
        {
            Entries = pending, DirectoriesVisited = dirs, ErrorCount = errorCount, ErrorPaths = errors, Excluded = excluded,
            EmptyDirectories = empty, Done = true, Truncated = truncated,
        };
    }

    public Task<TextReadResult> ReadTextAsync(string rootId, string path, long maxBytes, CancellationToken cancellationToken = default)
    {
        var node = Find(rootId, path);
        if (node is null || node.IsDirectory)
        {
            return Task.FromResult(new TextReadResult { Ok = false, Error = FsErrorKind.NotFound, Message = "Not found." });
        }

        if (node.Bytes is not null)
        {
            var binary = node.Bytes.AsSpan(0, Math.Min(node.Bytes.Length, 8192)).Contains((byte)0);
            return Task.FromResult(new TextReadResult
            {
                Ok = true, Binary = binary, Size = node.Size, ModifiedMs = node.ModifiedMs,
                Text = binary ? "" : System.Text.Encoding.UTF8.GetString(node.Bytes),
            });
        }

        var truncated = node.Content.Length > maxBytes;
        return Task.FromResult(new TextReadResult
        {
            Ok = true,
            Text = truncated ? node.Content[..(int)maxBytes] : node.Content,
            Truncated = truncated,
            Size = node.Size,
            ModifiedMs = node.ModifiedMs,
        });
    }

    public async Task<IReadOnlyList<TextReadResult>> ReadTextBatchAsync(string rootId, IReadOnlyList<string> paths, long maxBytes,
        CancellationToken cancellationToken = default)
    {
        var results = new List<TextReadResult>(paths.Count);
        foreach (var p in paths) results.Add(await ReadTextAsync(rootId, p, maxBytes, cancellationToken));
        return results;
    }

    public Task<ObjectUrlResult> CreateObjectUrlAsync(string rootId, string path, string owner)
    {
        var node = Find(rootId, path);
        return Task.FromResult(node is null || node.IsDirectory
            ? new ObjectUrlResult { Ok = false, Error = FsErrorKind.NotFound }
            : new ObjectUrlResult { Ok = true, Url = $"blob:test/{rootId}/{path}", Size = node.Size, ModifiedMs = node.ModifiedMs });
    }

    public Task ReleaseObjectUrlsAsync(string owner)
    {
        ReleasedOwners.Add(owner);
        return Task.CompletedTask;
    }

    public Task<bool> DownloadAsync(string rootId, string path)
    {
        Downloads.Add($"{rootId}:{path}");
        return Task.FromResult(Find(rootId, path) is { IsDirectory: false });
    }
}
