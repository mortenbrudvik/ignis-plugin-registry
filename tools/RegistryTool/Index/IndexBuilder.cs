using System.Globalization;
using System.Text;

namespace Ignis.PluginRegistry;

/// <summary>The index file's content: format 1, a sequence that only grows, when it was made and when it stops being trusted.</summary>
internal sealed record IndexDocument(int Format, long Sequence, string Generated, string Expires, IReadOnlyList<RegistryEntry> Plugins);

/// <summary>Builds <c>v1/index.json</c>: the entries as written, sorted by id, as UTF-8 without BOM, LF, one trailing LF.</summary>
public static class IndexBuilder
{
    public const int Format = 1;
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    /// <summary>The largest index build-index writes. Ignis downloads at most 5 MB, so this leaves room to act first.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public static byte[] Build(IReadOnlyList<RegistryEntry> entries, long sequence, DateTimeOffset generated)
    {
        var utc = generated.ToUniversalTime();
        // Whole seconds: truncate, never round up into the next second.
        utc = new DateTimeOffset(utc.Ticks - utc.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
        var document = new IndexDocument(
            Format, sequence,
            utc.ToString(TimeFormat, CultureInfo.InvariantCulture),
            utc.Add(Lifetime).ToString(TimeFormat, CultureInfo.InvariantCulture),
            entries.OrderBy(e => e.Id, StringComparer.Ordinal).ToList());
        return new UTF8Encoding(false).GetBytes(EntryJson.WriteIndex(document));
    }
}
