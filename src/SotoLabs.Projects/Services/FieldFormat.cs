using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;

namespace SotoLabs.Projects.Services;

/// <summary>Display formatting for custom field values (stored as invariant strings).</summary>
public static class FieldFormat
{
    public static string Display(CustomFieldDefinition field, string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return field.Type switch
        {
            CustomFieldType.Checkbox => value == "true" ? "Yes" : "No",
            CustomFieldType.Date when DateOnly.TryParse(value, CultureInfo.InvariantCulture, out var d) =>
                d.ToString("MMM d, yyyy", CultureInfo.InvariantCulture),
            CustomFieldType.Number when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) =>
                n.ToString("0.##", CultureInfo.CurrentCulture),
            CustomFieldType.Url => Links.Describe(value),
            _ => value,
        };
    }

    /// <summary>A sort key: numbers and dates sort by value, others alphabetically.</summary>
    public static IComparable SortKey(CustomFieldDefinition field, string? value) => field.Type switch
    {
        CustomFieldType.Number when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
        CustomFieldType.Number => double.MaxValue,
        CustomFieldType.Checkbox => value == "true" ? 0 : 1,
        _ => string.IsNullOrEmpty(value) ? "\uffff" : value.ToLowerInvariant(),
    };
}
