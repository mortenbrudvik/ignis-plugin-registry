namespace Ignis.PluginRegistry;

/// <summary>One plugin's entry file, <c>plugins/&lt;id&gt;.json</c>: where it lives and every version the registry lists.</summary>
public sealed record RegistryEntry(
    string Id,
    string Repo,
    string License,
    string? Withdrawn,
    IReadOnlyList<EntryVersion> Versions);

/// <summary>One listed version, pinned to a tag, a commit and the SHA-256 of its ZIP.</summary>
public sealed record EntryVersion(
    string Version,
    string Tag,
    string Commit,
    string Url,
    string Sha256,
    long Size,
    string Added,
    string? Withdrawn,
    ManifestSnapshot Manifest);

/// <summary>The listed parts of the version's <c>plugin.json</c>. Compared by value, the lists by their contents.</summary>
public sealed record ManifestSnapshot(
    string Name,
    string? Description,
    string? Author,
    string? Keyword,
    int ProtocolVersion,
    string? MinIgnisVersion,
    IReadOnlyList<string> Permissions,
    bool Global,
    bool Fallback,
    bool ItemSource,
    IReadOnlyList<string> SettingTypes)
{
    public bool Equals(ManifestSnapshot? other) =>
        other is not null
        && Name == other.Name
        && Description == other.Description
        && Author == other.Author
        && Keyword == other.Keyword
        && ProtocolVersion == other.ProtocolVersion
        && MinIgnisVersion == other.MinIgnisVersion
        && Permissions.SequenceEqual(other.Permissions)
        && Global == other.Global
        && Fallback == other.Fallback
        && ItemSource == other.ItemSource
        && SettingTypes.SequenceEqual(other.SettingTypes);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name);
        hash.Add(Description);
        hash.Add(Author);
        hash.Add(Keyword);
        hash.Add(ProtocolVersion);
        hash.Add(MinIgnisVersion);
        foreach (var p in Permissions) hash.Add(p);
        hash.Add(Global);
        hash.Add(Fallback);
        hash.Add(ItemSource);
        foreach (var s in SettingTypes) hash.Add(s);
        return hash.ToHashCode();
    }
}
