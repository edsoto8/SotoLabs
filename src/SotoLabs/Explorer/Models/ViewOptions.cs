namespace SotoLabs.Explorer.Models;

public enum SortColumn
{
    Name,
    Extension,
    Type,
    Size,
    Modified,
    Location,

    /// <summary>Search results only: best match first.</summary>
    Relevance,
}

public enum ViewMode
{
    Details,
    List,
    Grid,
    Columns,
}

public enum ListColumn
{
    Name,
    Extension,
    Type,
    Size,
    Modified,
    Location,
}

/// <summary>A column in Details view: identity, visibility and width in pixels.</summary>
public sealed class ColumnSetting
{
    public ListColumn Column { get; set; }
    public bool Visible { get; set; } = true;
    public int Width { get; set; }

    public ColumnSetting Clone() => (ColumnSetting)MemberwiseClone();

    public static List<ColumnSetting> Defaults() =>
    [
        new() { Column = ListColumn.Name, Width = 320 },
        new() { Column = ListColumn.Modified, Width = 150 },
        new() { Column = ListColumn.Type, Width = 140 },
        new() { Column = ListColumn.Size, Width = 90 },
        new() { Column = ListColumn.Extension, Width = 70, Visible = false },
        new() { Column = ListColumn.Location, Width = 260, Visible = false },
    ];

    public static string Title(ListColumn c) => c switch
    {
        ListColumn.Name => "Name",
        ListColumn.Extension => "Ext",
        ListColumn.Type => "Type",
        ListColumn.Size => "Size",
        ListColumn.Modified => "Modified",
        ListColumn.Location => "Location",
        _ => c.ToString(),
    };

    public static SortColumn SortFor(ListColumn c) => c switch
    {
        ListColumn.Extension => SortColumn.Extension,
        ListColumn.Type => SortColumn.Type,
        ListColumn.Size => SortColumn.Size,
        ListColumn.Modified => SortColumn.Modified,
        ListColumn.Location => SortColumn.Location,
        _ => SortColumn.Name,
    };
}

public readonly record struct SortSpec(SortColumn Column, bool Descending, bool FoldersFirst = true);
