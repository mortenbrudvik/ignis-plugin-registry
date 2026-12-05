using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ignis.PluginRegistry;

/// <summary>Reads and writes entry files in their one canonical form: camelCase, nulls written, 2-space indent, LF, trailing newline.</summary>
public static class EntryJson
{
    // Source-generated, but with options the attribute can't express: plain-text escaping (so 'Don't' and 'für' stay
    // as written), the failure of a missing or null field that is not declared nullable, and the refusal of a property
    // the entry doesn't have (a misspelt "witdrawn" would otherwise vanish), of a name in another letter case and of a
    // property given twice (which value counts would depend on the reader).
    private static readonly EntryJsonContext Context = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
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

    /// <summary>
    /// True when the text is exactly what <see cref="Write"/> gives for it. An entry file has one spelling, so what the
    /// reviewer reads in the diff is what Ignis reads: no escapes that hide text, no reordered or extra whitespace.
    /// </summary>
    public static bool IsCanonical(string text)
    {
        try
        {
            return Write(Read(text)) == text;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    // Strict: bytes that are not UTF-8 throw instead of turning into U+FFFD, which would read as a different entry.
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The bytes of an entry file as <see cref="Write"/> gives them: UTF-8 without a byte order mark.</summary>
    public static byte[] CanonicalBytes(RegistryEntry entry) => StrictUtf8.GetBytes(Write(entry));

    /// <summary>
    /// The text of an entry file's bytes, for reading. A byte order mark is skipped (the file is still not canonical);
    /// bytes that are not UTF-8 are refused.
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        var body = bytes is [0xEF, 0xBB, 0xBF, ..] ? bytes.AsSpan(3) : bytes.AsSpan();
        try
        {
            return StrictUtf8.GetString(body);
        }
        catch (System.Text.DecoderFallbackException ex)
        {
            throw new InvalidDataException("The entry file is not valid UTF-8.", ex);
        }
    }

    /// <summary>
    /// True when the bytes are exactly what <see cref="CanonicalBytes"/> gives for them, as <c>build-index</c> requires:
    /// no byte order mark, no bytes that are not UTF-8, and the text <see cref="IsCanonical(string)"/> accepts.
    /// </summary>
    public static bool IsCanonical(byte[] bytes)
    {
        try
        {
            return bytes.AsSpan().SequenceEqual(CanonicalBytes(Read(Decode(bytes))));
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>The problem for an entry file that is not in canonical form, with the command that fixes it.</summary>
    public static string FormProblem(string fileName) =>
        $"plugins/{fileName} is not in the form RegistryTool writes; run: dotnet run --project tools/RegistryTool -- format plugins/{fileName}";
}

[JsonSerializable(typeof(RegistryEntry))]
[JsonSerializable(typeof(IndexDocument))]
internal sealed partial class EntryJsonContext : JsonSerializerContext;
