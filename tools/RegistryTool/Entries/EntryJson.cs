using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ignis.PluginRegistry;

/// <summary>Reads and writes entry files in their one canonical form: camelCase, nulls written, 2-space indent, LF, trailing newline.</summary>
public static class EntryJson
{
    public static RegistryEntry Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, EntryJsonContext.Default.RegistryEntry)
                ?? throw new InvalidDataException("The entry file is empty (it holds null).");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The entry file is not valid: {ex.Message}", ex);
        }
    }

    public static string Write(RegistryEntry entry) =>
        JsonSerializer.Serialize(entry, EntryJsonContext.Default.RegistryEntry).Replace("\r\n", "\n") + "\n";
}

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(RegistryEntry))]
internal sealed partial class EntryJsonContext : JsonSerializerContext;
