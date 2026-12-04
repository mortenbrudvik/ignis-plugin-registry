using System.Text;

namespace Ignis.PluginRegistry;

/// <summary>The plugin table in the README: one row per listed plugin, made from the entries and kept between two markers.</summary>
public static class ReadmeTable
{
    public const string StartMarker = "<!-- plugins:start -->";
    public const string EndMarker = "<!-- plugins:end -->";

    /// <summary>The table, sorted by id. A plugin withdrawn as a whole, or without a version that is not withdrawn, is left out.</summary>
    public static string Render(IReadOnlyList<RegistryEntry> entries)
    {
        var sb = new StringBuilder();
        sb.Append("| Plugin | Version | Author | What it does | Permissions |\n");
        sb.Append("| --- | --- | --- | --- | --- |\n");
        foreach (var entry in entries.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            if (entry.Withdrawn is not null || Newest(entry) is not { } version) continue;
            var m = version.Manifest;
            sb.Append("| ").Append(Plugin(entry.Repo, m.Name))
                .Append(" | ").Append(ReviewSummary.Escape(version.Version))
                .Append(" | ").Append(m.Author is null ? "" : ReviewSummary.Escape(m.Author))
                .Append(" | ").Append(m.Description is null ? "" : ReviewSummary.Escape(m.Description))
                .Append(" | ").Append(Permissions(m))
                .Append(" |\n");
        }
        return sb.ToString();
    }

    /// <summary>The README with only the text between the two markers replaced; the markers stay.</summary>
    public static string Apply(string readme, string table)
    {
        var start = readme.IndexOf(StartMarker, StringComparison.Ordinal);
        var end = readme.IndexOf(EndMarker, StringComparison.Ordinal);
        if (start < 0 || end < start
            || readme.IndexOf(StartMarker, start + 1, StringComparison.Ordinal) >= 0
            || readme.IndexOf(EndMarker, end + 1, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException($"README.md must hold {StartMarker} and then {EndMarker}, each once, in that order.");
        var tableStart = start + StartMarker.Length;
        return readme[..tableStart] + "\n" + table + readme[end..];
    }

    private static string Plugin(string repo, string name) =>
        ReviewSummary.IsPlainRepo(repo)
            ? $"[{ReviewSummary.Escape(name)}]({ReviewSummary.Link(repo, null, null)})"
            : ReviewSummary.Escape(name);

    private static string Permissions(ManifestSnapshot m)
    {
        var parts = new List<string>();
        parts.Add(m.Permissions.Count == 0 ? "none" : string.Join(", ", m.Permissions.Select(ReviewSummary.Escape)));
        if (m.Global || m.Fallback) parts.Add("sees all typing");
        return string.Join(", ", parts);
    }

    private static EntryVersion? Newest(RegistryEntry entry) =>
        entry.Versions
            .Where(v => v.Withdrawn is null)
            .OrderBy(v => System.Version.TryParse(v.Version, out var parsed) ? parsed : new Version(0, 0))
            .LastOrDefault();
}
