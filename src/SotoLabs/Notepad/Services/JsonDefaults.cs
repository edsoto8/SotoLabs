using System.Text.Json;
using System.Text.Json.Serialization;

namespace SotoLabs.Notepad.Services;

internal static class JsonDefaults
{
    /// <summary>Options for data persisted in the browser: enums by name so reordering never corrupts stored data.</summary>
    public static readonly JsonSerializerOptions Storage = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}
