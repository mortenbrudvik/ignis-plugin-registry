using System.Globalization;
using System.Text.RegularExpressions;

namespace Ignis.PluginRegistry;

/// <summary>The rules an entry file must follow. Problems are sentences a plugin author can act on; an empty list means the entry is fine.</summary>
public static partial class EntryRules
{
    // Windows treats these as the device even with an extension ("con.tools"), so they can't be file names.
    [GeneratedRegex("^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\\..*)?\\z", RegexOptions.IgnoreCase)] private static partial Regex ReservedDeviceName();
    // The one definition of each: ManifestRules checks plugin.json's id with IdPattern, and ReviewSummary decides with
    // RepoPattern what may become a link.
    /// <summary>Ignis's id rule: a letter or digit first, then letters, digits, '.', '_' and '-', at most 128 characters.</summary>
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\z")] internal static partial Regex IdPattern();
    /// <summary>A plain <c>owner/name</c>.</summary>
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*/[A-Za-z0-9._-]+\\z")] internal static partial Regex RepoPattern();
    // Three numbers without leading zeros, so a version has one spelling ("1.2.3", never "01.2.3").
    [GeneratedRegex("^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\z")] private static partial Regex VersionPattern();
    [GeneratedRegex("^[0-9a-f]{40}\\z")] private static partial Regex CommitPattern();
    [GeneratedRegex("^[0-9a-f]{64}\\z")] private static partial Regex Sha256Pattern();

    /// <summary>
    /// Checks an entry that is already merged, as build-index does: every version in it was checked when it was added,
    /// so, like a version already on main in <see cref="Check"/>, a version's url must have the shape of a release
    /// asset but may name the repository the plugin had then.
    /// </summary>
    public static IReadOnlyList<string> CheckListed(RegistryEntry entry, string fileName, IReadOnlyCollection<string> otherIds) =>
        Check(entry, fileName, otherIds, onMain: null, isListed: _ => true);

    /// <param name="entry">The entry as it is in the pull request.</param>
    /// <param name="fileName">Its file name, for example <c>acme.weather.json</c>.</param>
    /// <param name="otherIds">The ids of the other entries in the registry.</param>
    /// <param name="onMain">The same entry as it is on main, or null for a new plugin.</param>
    public static IReadOnlyList<string> Check(
        RegistryEntry entry, string fileName, IReadOnlyCollection<string> otherIds, RegistryEntry? onMain) =>
        Check(entry, fileName, otherIds, onMain, v => onMain?.Versions.Any(o => o.Version == v.Version) == true);

    private static IReadOnlyList<string> Check(
        RegistryEntry entry, string fileName, IReadOnlyCollection<string> otherIds, RegistryEntry? onMain,
        Func<EntryVersion, bool> isListed)
    {
        var problems = new List<string>();
        var file = $"plugins/{fileName}";

        if (fileName != entry.Id + ".json")
            problems.Add($"{file}: the id \"{entry.Id}\" must equal the file name without \".json\".");

        if (!IdPattern().IsMatch(entry.Id))
            problems.Add($"{file}: id \"{entry.Id}\" is not allowed; use letters, digits, '.', '_' and '-', start with a letter or digit, at most 128 characters.");

        if (ReservedDeviceName().IsMatch(entry.Id))
            problems.Add($"{file}: The id \"{entry.Id}\" is a name Windows reserves.");

        var clash = otherIds.FirstOrDefault(o => string.Equals(o, entry.Id, StringComparison.OrdinalIgnoreCase));
        if (clash is not null)
            problems.Add($"{file}: id \"{entry.Id}\" differs only in letter case from the existing id \"{clash}\".");

        if (entry.Withdrawn is not null && string.IsNullOrWhiteSpace(entry.Withdrawn))
            problems.Add($"{file}: withdrawn must be a reason, or null.");

        if (!RepoPattern().IsMatch(entry.Repo))
            problems.Add($"{file}: repo \"{entry.Repo}\" must be written owner/name.");

        if (string.IsNullOrWhiteSpace(entry.License))
            problems.Add($"{file}: license is required (an SPDX identifier such as \"MIT\").");

        var seen = new HashSet<string>();
        foreach (var v in entry.Versions)
        {
            if (!seen.Add(v.Version))
                problems.Add($"{file}: version {v.Version} is listed twice.");
            CheckVersion(entry, v, isListed(v), file, problems);
        }

        // A withdrawn plugin takes no new versions, whether main or the pull request withdraws it.
        var withdrawal = onMain?.Withdrawn is { } onMainReason ? $"withdrawn on main ({onMainReason})"
            : entry.Withdrawn is { } reason ? $"withdrawn ({reason})"
            : null;
        if (withdrawal is not null)
            foreach (var v in entry.Versions.Where(v => !isListed(v)))
                problems.Add($"{file}: version {v.Version} is new, but the plugin is {withdrawal}; a withdrawn plugin takes no new versions.");

        if (onMain is not null)
            CheckListedVersions(entry, onMain, file, problems);

        return problems;
    }

    // A listed version can't change (CheckListedVersions), so its url is the one it was listed with: after a repo
    // change it names the old repository, which is fine. A new version must come from the entry's repo as it is now.
    private static void CheckVersion(RegistryEntry entry, EntryVersion v, bool listed, string file, List<string> problems)
    {
        var at = $"{file}: version {v.Version}";

        if (!VersionPattern().IsMatch(v.Version))
            problems.Add($"{file}: version \"{v.Version}\" must be three numbers like 1.2.3, without leading zeros.");

        if (v.Tag != "v" + v.Version)
            problems.Add($"{at}: tag \"{v.Tag}\" must be \"v{v.Version}\".");

        if (!CommitPattern().IsMatch(v.Commit))
            problems.Add($"{at}: commit \"{v.Commit}\" must be 40 lowercase hex characters.");

        if (!IsReleaseAsset(listed ? null : entry.Repo, v.Tag, v.Url))
            problems.Add($"{at}: url \"{v.Url}\" must be https://github.com/{(listed ? "<owner>/<name>" : entry.Repo)}/releases/download/{v.Tag}/ followed by a file name ending .zip.");

        if (!Sha256Pattern().IsMatch(v.Sha256))
            problems.Add($"{at}: sha256 \"{v.Sha256}\" must be 64 lowercase hex characters.");

        if (v.Size <= 0)
            problems.Add($"{at}: size {v.Size} must be greater than zero.");

        if (!DateOnly.TryParseExact(v.Added, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            problems.Add($"{at}: added \"{v.Added}\" must be a date written yyyy-MM-dd.");

        if (v.Withdrawn is not null && string.IsNullOrWhiteSpace(v.Withdrawn))
            problems.Add($"{at}: withdrawn must be a reason, or null.");

        // The same sets ManifestRules checks plugin.json against: the registry lists nothing it would not accept.
        foreach (var p in v.Manifest.Permissions)
            if (!ManifestRules.KnownPermissions.Contains(p, StringComparer.Ordinal))
                problems.Add($"{at}: manifest permission \"{p}\" is not one the registry allows.");
        foreach (var t in v.Manifest.SettingTypes)
            if (!ManifestRules.KnownSettingTypes.Contains(t, StringComparer.Ordinal))
                problems.Add($"{at}: manifest setting type \"{t}\" is not one the registry allows.");
    }

    /// <summary>https://github.com/&lt;owner&gt;/&lt;name&gt;/releases/download/&lt;tag&gt;/&lt;file&gt;.zip, of <paramref name="repo"/> when it is given.</summary>
    private static bool IsReleaseAsset(string? repo, string tag, string url)
    {
        const string Host = "https://github.com/";
        if (!url.StartsWith(Host, StringComparison.Ordinal)) return false;
        // owner, name, "releases", "download", tag, file: a tag with a '/' (not a valid tag) gives more parts and fails.
        var parts = url[Host.Length..].Split('/');
        if (parts.Length != 6 || parts[2] != "releases" || parts[3] != "download" || parts[4] != tag) return false;
        var urlRepo = parts[0] + "/" + parts[1];
        if (!RepoPattern().IsMatch(urlRepo) || (repo is not null && urlRepo != repo)) return false;
        var name = parts[5];
        return name.Length > ".zip".Length
            && name.EndsWith(".zip", StringComparison.Ordinal)
            && name.IndexOfAny(['?', '#', ' ']) < 0;
    }

    private static void CheckListedVersions(RegistryEntry entry, RegistryEntry onMain, string file, List<string> problems)
    {
        foreach (var old in onMain.Versions)
        {
            var now = entry.Versions.FirstOrDefault(v => v.Version == old.Version);
            if (now is null)
            {
                problems.Add($"{file}: version {old.Version} is already listed and can't be removed (withdraw it instead).");
                continue;
            }

            var changed = ChangedFields(old, now);
            if (changed.Count > 0)
                problems.Add($"{file}: version {old.Version} is already listed and can't change ({string.Join(", ", changed)} differ{(changed.Count == 1 ? "s" : "")}).");
        }
    }

    private static List<string> ChangedFields(EntryVersion a, EntryVersion b)
    {
        var changed = new List<string>();
        if (a.Tag != b.Tag) changed.Add("tag");
        if (a.Commit != b.Commit) changed.Add("commit");
        if (a.Url != b.Url) changed.Add("url");
        if (a.Sha256 != b.Sha256) changed.Add("sha256");
        if (a.Size != b.Size) changed.Add("size");
        if (a.Added != b.Added) changed.Add("added");
        if (!a.Manifest.Equals(b.Manifest)) changed.Add("manifest");
        return changed;
    }
}
