using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>Most-recently-used list for File › Recent files.</summary>
public sealed class RecentFilesList
{
    public const int MaxEntries = 10;

    private readonly List<RecentFile> entries = [];

    public IReadOnlyList<RecentFile> Entries => entries;

    public void Load(IEnumerable<RecentFile>? items)
    {
        entries.Clear();
        if (items is null) return;
        foreach (var item in items.Where(i => i is not null && !string.IsNullOrEmpty(i.Id) && !string.IsNullOrEmpty(i.Name)))
        {
            if (entries.All(e => e.Id != item.Id)) entries.Add(item);
            if (entries.Count == MaxEntries) break;
        }
    }

    /// <summary>Moves an entry to the top. Returns ids evicted by the size limit.</summary>
    public IReadOnlyList<string> Touch(RecentFile file)
    {
        entries.RemoveAll(e => e.Id == file.Id);
        entries.Insert(0, file);
        if (entries.Count <= MaxEntries) return [];
        var evicted = entries.Skip(MaxEntries).Select(e => e.Id).ToList();
        entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
        return evicted;
    }

    public bool Remove(string id) => entries.RemoveAll(e => e.Id == id) > 0;

    public void Clear() => entries.Clear();
}
