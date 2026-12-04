using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ignis.PluginRegistry;

/// <summary>Reads and writes entry files in their one canonical form: camelCase, nulls written, 2-space indent, LF, trailing newline.</summary>
public static class EntryJson
{
    // Source-generated, but with options the attribute can't express: plain-text escaping (so 'Don't' and 'für' stay
    // as written) and the failure of a missing or null field that is not declared nullable.
    private static readonly EntryJsonContext Context = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    });

    public static RegistryEntry Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, Context.RegistryEntry)
                ?? throw new InvalidDataException("The entry file is empty (it holds null).");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The entry file is not valid: {ex.Message}", ex);
        }
    }

    public static string Write(RegistryEntry entry) =>
        JsonSerializer.Serialize(entry, Context.RegistryEntry).Replace("\r\n", "\n") + "\n";
}

[JsonSerializable(typeof(RegistryEntry))]
internal sealed partial class EntryJsonContext : JsonSerializerContext;
