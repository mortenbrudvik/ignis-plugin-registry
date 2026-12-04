namespace Ignis.PluginRegistry;

/// <summary>An entry file a pull request touches. <see cref="Content"/> is null when the file is deleted; <see cref="OnMainContent"/> is null for a new file.</summary>
public sealed record ChangedEntry(string FileName, string? Content, string? OnMainContent);

/// <summary>Where <c>check</c> learns what the pull request changed. The real one asks git; tests use fakes.</summary>
public interface IEntrySource
{
    Task<IReadOnlyList<ChangedEntry>> ChangedAsync(string baseRef, CancellationToken ct);

    /// <summary>The ids (file name stems) of all entries in the working tree.</summary>
    Task<IReadOnlyCollection<string>> OtherIdsAsync(CancellationToken ct);
}

/// <summary>Asks git, in the current directory.</summary>
public sealed class GitEntrySource : IEntrySource
{
    public async Task<IReadOnlyList<ChangedEntry>> ChangedAsync(string baseRef, CancellationToken ct)
    {
        if (baseRef.StartsWith('-')) throw new InvalidOperationException("The base ref must not start with \"-\".");

        var diff = await GitAsync(ct, "-c", "core.quotepath=false", "diff", "--name-only", "--no-renames", $"{baseRef}...HEAD", "--", "plugins/");
        if (diff.ExitCode != 0)
            throw new InvalidOperationException($"git diff failed: {diff.Stderr.Trim()}");

        var changed = new List<ChangedEntry>();
        foreach (var path in Lines(diff.Stdout).Where(IsEntryPath))
        {
            var now = await GitAsync(ct, "show", $"HEAD:{path}");
            var before = await GitAsync(ct, "show", $"{baseRef}:{path}");
            changed.Add(new ChangedEntry(path["plugins/".Length..],
                now.ExitCode == 0 ? now.Stdout : null,
                before.ExitCode == 0 ? before.Stdout : null));
        }
        return changed;
    }

    public async Task<IReadOnlyCollection<string>> OtherIdsAsync(CancellationToken ct)
    {
        var tree = await GitAsync(ct, "-c", "core.quotepath=false", "ls-tree", "--name-only", "HEAD", "plugins/");
        if (tree.ExitCode != 0)
            throw new InvalidOperationException($"git ls-tree failed: {tree.Stderr.Trim()}");
        return Lines(tree.Stdout).Where(IsEntryPath).Select(p => Path.GetFileNameWithoutExtension(p)).ToList();
    }

    private static bool IsEntryPath(string path) =>
        path.StartsWith("plugins/", StringComparison.Ordinal)
        && path.EndsWith(".json", StringComparison.Ordinal)
        && path.IndexOf('/', "plugins/".Length) < 0;

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<(int ExitCode, string Stdout, string Stderr)> GitAsync(CancellationToken ct, params string[] args)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        return await ProcessRunner.RunAsync("git", args, limit.Token);
    }
}
