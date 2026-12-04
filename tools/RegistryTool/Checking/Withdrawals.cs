namespace Ignis.PluginRegistry;

/// <summary>One change to a <c>withdrawn</c> field against main. <see cref="Version"/> is null for the plugin as a whole.</summary>
internal sealed record WithdrawalChange(string? Version, string? Before, string? After)
{
    private string What => Version is null ? "the plugin" : $"version {Version}";

    /// <summary>The line in the review summary (plain text; the summary escapes it).</summary>
    public string SummaryLine => (Before, After) switch
    {
        (null, { } reason) => Version is null ? $"Plugin withdrawn: {reason}" : $"Version {Version} withdrawn: {reason}",
        ({ } was, null) => $"Withdrawal of {What} cleared (was: {was})",
        _ => $"Withdrawal of {What} changed to: {After} (was: {Before})",
    };

    /// <summary>Clearing a withdrawal offers the plugin or version again, so the reviewer is warned.</summary>
    public string? Warning(string file) => (Before, After) is ({ } was, null)
        ? $"{file}: the withdrawal of {What} is cleared (it was: {was}); Ignis will offer {(Version is null ? "it" : "the version")} again."
        : null;
}

internal static class Withdrawals
{
    /// <summary>
    /// Every change to <c>withdrawn</c> between main and the pull request: the plugin's first, then each version's in
    /// the entry's order. With no entry on main, every withdrawal the entry holds is new.
    /// </summary>
    public static IReadOnlyList<WithdrawalChange> Changes(RegistryEntry entry, RegistryEntry? onMain)
    {
        var changes = new List<WithdrawalChange>();
        if (onMain?.Withdrawn != entry.Withdrawn)
            changes.Add(new WithdrawalChange(null, onMain?.Withdrawn, entry.Withdrawn));

        foreach (var v in entry.Versions)
        {
            var before = onMain?.Versions.FirstOrDefault(o => o.Version == v.Version)?.Withdrawn;
            if (before != v.Withdrawn)
                changes.Add(new WithdrawalChange(v.Version, before, v.Withdrawn));
        }
        return changes;
    }
}
