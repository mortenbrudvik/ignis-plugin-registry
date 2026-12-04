using System.Text;

namespace Ignis.PluginRegistry;

/// <summary>
/// What check learned besides the entry: the withdrawal changes, each new version's verified attestation, and for a
/// new plugin the license GitHub recognises (as shown: an SPDX id, "none recognised" or "could not be read"; null when not asked).
/// </summary>
internal sealed record ReviewFacts(
    IReadOnlyList<WithdrawalChange> Withdrawals, IReadOnlyDictionary<string, AttestationResult> Attested, string? GitHubLicense = null);

/// <summary>The markdown the registry owner reads to review a pull request: what each new version is and what it may do.</summary>
internal static class ReviewSummary
{
    // The words of the Ignis launcher's permission text, so the owner reads what the user will read.
    private const string SeesEverything = "Sees everything you type in Ignis.";

    // One phrase for each permission in ManifestRules.KnownPermissions, no more (a test keeps the two the same).
    internal static readonly Dictionary<string, string> Phrases = new(StringComparer.Ordinal)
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
        ReviewFacts facts, IReadOnlyList<string> problems, IReadOnlyList<string> warnings)
    {
        var sb = new StringBuilder();
        sb.Append("## ").Append(Escape(entry.Id)).Append(onMain is null ? " (new plugin)" : "").Append("\n\n");
        sb.Append("Repository: ").Append(Link(entry.Repo, null, null)).Append("  \nLicense: ").Append(Escape(entry.License))
            .Append(facts.GitHubLicense is { } gitHub ? Escape($" (GitHub: {gitHub})") : "").Append("\n\n");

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
            sb.Append("- Source: ").Append(Link(entry.Repo, "tree", v.Commit)).Append('\n');
            // Text, never a link: the reviewer reads which workflow built it, at the attested commit.
            if (facts.Attested.TryGetValue(v.Version, out var attestation))
                sb.Append("- Built by: ").Append(attestation.SignerWorkflow is { } signer ? Escape(signer) : "not named in the attestation").Append('\n');
            if (previous is not null)
                sb.Append("- Changes since ").Append(Escape(previous.Version)).Append(": ")
                    .Append(Link(entry.Repo, "compare", previous.Commit + "..." + v.Commit)).Append('\n');
            sb.Append('\n');
        }

        if (newVersions.Count == 0)
            sb.Append("No new versions.\n\n");

        AppendList(sb, "Withdrawals", facts.Withdrawals.Select(w => w.SummaryLine).ToList());
        AppendList(sb, "Problems", problems);
        AppendList(sb, "Warnings", warnings);
        return sb.ToString();
    }

    /// <summary>The summary line for an entry file a pull request deletes.</summary>
    public static string Removed(string id) => $"## {Escape(id)}\n\nThe entry was removed.\n\n";

    // The one place a link is built. A link is made only from a repo and commits that look like themselves (an entry
    // with problems may hold anything); otherwise the text is shown as inert code, without a link.
    internal static string Link(string repo, string? kind, string? range)
    {
        var path = kind is null ? "" : $"/{kind}/{range}";
        var plain = IsPlainRepo(repo)
            && System.Text.RegularExpressions.Regex.IsMatch(path, @"^(/(tree|compare)/[0-9a-f]{40}(\.\.\.[0-9a-f]{40})?)?\z");
        return plain ? $"https://github.com/{repo}{path}" : "`" + new string((repo + path).Select(c => char.IsControl(c) || c == '`' ? ' ' : c).ToArray()) + "`";
    }

    /// <summary>True when the text is a clean <c>owner/name</c>, safe to put in a link.</summary>
    internal static bool IsPlainRepo(string repo) => EntryRules.RepoPattern().IsMatch(repo);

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
        // Stop GitHub from turning stranger text into links and mentions.
        text = text.Replace("@", "@\u200B").Replace("://", ":/\u200B/").Replace("www.", "www\u200B.");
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
