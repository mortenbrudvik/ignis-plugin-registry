using System.Text;

namespace Ignis.PluginRegistry;

/// <summary>The markdown the registry owner reads to review a pull request: what each new version is and what it may do.</summary>
internal static class ReviewSummary
{
    // The words of the Ignis launcher's permission text, so the owner reads what the user will read.
    private const string SeesEverything = "Sees everything you type in Ignis.";

    private static readonly Dictionary<string, string> Phrases = new(StringComparer.Ordinal)
    {
        ["clipboard"] = "read and change the clipboard",
        ["paste"] = "paste into other apps",
        ["notifications"] = "show notifications",
        ["launch"] = "start programs",
        ["network"] = "use the network",
        ["windows"] = "bring its windows to the front",
    };

    public static string Build(
        RegistryEntry entry, RegistryEntry? onMain, IReadOnlyList<EntryVersion> newVersions,
        IReadOnlyList<string> problems, IReadOnlyList<string> warnings)
    {
        var sb = new StringBuilder();
        sb.Append("## ").Append(Escape(entry.Id)).Append(onMain is null ? " (new plugin)" : "").Append("\n\n");
        sb.Append("Repository: https://github.com/").Append(entry.Repo).Append("  \nLicense: ").Append(Escape(entry.License)).Append("\n\n");

        var previous = Newest(onMain);
        foreach (var v in newVersions)
        {
            var m = v.Manifest;
            sb.Append("### Version ").Append(Escape(v.Version)).Append(" of ").Append(Escape(m.Name)).Append("\n\n");
            sb.Append("- Size: ").Append(v.Size).Append(" bytes\n");
            if (m.Description is not null) sb.Append("- Description: ").Append(Escape(m.Description)).Append('\n');
            if (m.Author is not null) sb.Append("- Author: ").Append(Escape(m.Author)).Append('\n');
            if (m.Global || m.Fallback) sb.Append("- ").Append(SeesEverything).Append('\n');
            sb.Append("- ").Append(Permissions(m.Permissions)).Append('\n');
            sb.Append("- Source: https://github.com/").Append(entry.Repo).Append("/tree/").Append(v.Commit).Append('\n');
            if (previous is not null)
                sb.Append("- Changes since ").Append(Escape(previous.Version)).Append(": https://github.com/").Append(entry.Repo)
                    .Append("/compare/").Append(previous.Commit).Append("...").Append(v.Commit).Append('\n');
            sb.Append('\n');
        }

        if (newVersions.Count == 0)
            sb.Append("No new versions.\n\n");

        AppendList(sb, "Problems", problems);
        AppendList(sb, "Warnings", warnings);
        return sb.ToString();
    }

    /// <summary>The summary line for an entry file a pull request deletes.</summary>
    public static string Removed(string id) => $"## {Escape(id)}\n\nThe entry was removed.\n\n";

    // A link is made only from a repo and commits that look like themselves (an entry with problems may hold anything).
    private static string Link(string repo, string path)
    {
        var plain = System.Text.RegularExpressions.Regex.IsMatch(repo, "^[A-Za-z0-9][A-Za-z0-9._-]*/[A-Za-z0-9._-]+$")
            && System.Text.RegularExpressions.Regex.IsMatch(path, @"^(/(tree|compare)/[0-9a-f]{40}(\.\.\.[0-9a-f]{40})?)?$");
        return plain ? $"https://github.com/{repo}{path}" : "(not a valid repository or commit)";
    }

    private static string Permissions(IReadOnlyList<string> permissions)
    {
        var known = permissions.Distinct(StringComparer.Ordinal).Select(p => Phrases.GetValueOrDefault(p)).OfType<string>().ToList();
        var unknown = permissions.Distinct(StringComparer.Ordinal).Where(p => !Phrases.ContainsKey(p)).ToList();
        var parts = new List<string>();
        if (known.Count > 0)
            parts.Add("Can " + (known.Count == 1 ? known[0] : string.Join(", ", known.Take(known.Count - 1)) + " and " + known[^1]) + ".");
        if (unknown.Count > 0)
            parts.Add("Asks for permissions Ignis has no words for: " + string.Join(", ", unknown.Select(Escape)) + ".");
        return parts.Count == 0 ? "Asks for no permissions." : string.Join(" ", parts);
    }

    private static EntryVersion? Newest(RegistryEntry? entry)
    {
        if (entry is null || entry.Versions.Count == 0) return null;
        return entry.Versions
            .OrderBy(v => System.Version.TryParse(v.Version, out var parsed) ? parsed : new Version(0, 0))
            .Last();
    }

    private static void AppendList(StringBuilder sb, string title, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) return;
        sb.Append("**").Append(title).Append(":**\n\n");
        foreach (var line in lines) sb.Append("- ").Append(Escape(line)).Append('\n');
        sb.Append('\n');
    }

    /// <summary>Makes text written by a stranger inert: markdown punctuation is escaped, HTML is turned into entities, lines are joined.</summary>
    internal static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '&': sb.Append("&amp;"); break;
                case '\r' or '\n': sb.Append(' '); break;
                case '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '(' or ')' or '#' or '+' or '!' or '|' or '~':
                    sb.Append('\\').Append(c); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}
