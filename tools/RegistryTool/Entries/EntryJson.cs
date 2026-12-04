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

    /// <summary>The index document in the same form as an entry file, so each plugin in it has exactly its entry file's shape.</summary>
    internal static string WriteIndex(IndexDocument index) =>
        JsonSerializer.Serialize(index, Context.IndexDocument).Replace("\r\n", "\n") + "\n";

    public static string Write(RegistryEntry entry) =>
        JsonSerializer.Serialize(entry, Context.RegistryEntry).Replace("\r\n", "\n") + "\n";
}

[JsonSerializable(typeof(RegistryEntry))]
[JsonSerializable(typeof(IndexDocument))]
internal sealed partial class EntryJsonContext : JsonSerializerContext;
