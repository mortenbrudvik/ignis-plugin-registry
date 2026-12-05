namespace Ignis.PluginRegistry;

/// <summary>
/// A file a pull request touches under <c>plugins/</c>, as the bytes git stores (a byte order mark and bytes that are
/// not UTF-8 included, so check sees what build-index will). <see cref="Content"/> is null when the file is deleted;
/// <see cref="OnMainContent"/> is null for a new file; <see cref="Problem"/> is set for a file that doesn't belong there.
/// </summary>
public sealed record ChangedEntry(string FileName, byte[]? Content, byte[]? OnMainContent, string? Problem = null);

/// <summary>Where <c>check</c> learns what the pull request changed. The real one asks git; tests use fakes.</summary>
public interface IEntrySource
{
    Task<IReadOnlyList<ChangedEntry>> ChangedAsync(string baseRef, CancellationToken ct);

    /// <summary>The ids (file name stems) of all entries in the working tree.</summary>
    Task<IReadOnlyCollection<string>> OtherIdsAsync(CancellationToken ct);
}

/// <summary>What <c>git cat-file blob &lt;rev&gt;:&lt;path&gt;</c> said: the bytes, that the path isn't in that revision, or a real failure.</summary>
public sealed record ShowResult(byte[]? Content, bool Absent, string? Error)
{
    public static ShowResult Map(int exitCode, byte[] stdout, string stderr)
    {
        if (exitCode == 0) return new ShowResult(stdout, false, null);
        // git says these for a path that isn't in the revision; anything else (bad revision, broken repository) is an error.
        if (stderr.Contains("does not exist in", StringComparison.Ordinal)
            || stderr.Contains("exists on disk, but not in", StringComparison.Ordinal))
            return new ShowResult(null, true, null);
        var detail = stderr.Trim();
        return new ShowResult(null, false, $"git show failed (exit code {exitCode})" + (detail.Length > 0 ? $": {detail}" : "."));
    }
}

/// <summary>Asks git, in <paramref name="repository"/> or, without one, in the current directory.</summary>
public sealed class GitEntrySource(string? repository = null) : IEntrySource
{
    public const string NotAnEntry = "Only plugins/<id>.json files belong in plugins/.";

    public async Task<IReadOnlyList<ChangedEntry>> ChangedAsync(string baseRef, CancellationToken ct)
    {
        if (baseRef.StartsWith('-')) throw new InvalidOperationException("The base ref must not start with \"-\".");

        var diff = await GitAsync(ct, DiffArguments(baseRef));
        if (diff.ExitCode != 0)
            throw new InvalidOperationException($"git diff failed: {diff.Stderr.Trim()}");

        var changed = new List<ChangedEntry>();
        foreach (var path in ChangedPaths(diff.Stdout))
        {
            var name = path["plugins/".Length..];
            var now = await ShowAsync(ct, $"HEAD:{path}");
            var before = await ShowAsync(ct, $"{baseRef}:{path}");
            if (now.Error is not null || before.Error is not null)
                throw new InvalidOperationException($"plugins/{name}: {now.Error ?? before.Error}");

            if (!IsEntryPath(path))
            {
                // A deleted stray file is fine; one that is still there doesn't belong.
                if (!now.Absent) changed.Add(new ChangedEntry(name, now.Content, before.Content, NotAnEntry));
                continue;
            }
            changed.Add(new ChangedEntry(name, now.Content, before.Content));
        }
        return changed;
    }

    public async Task<IReadOnlyCollection<string>> OtherIdsAsync(CancellationToken ct)
    {
        var tree = await GitAsync(ct, LsTreeArguments);
        if (tree.ExitCode != 0)
            throw new InvalidOperationException($"git ls-tree failed: {tree.Stderr.Trim()}");
        return EntryIds(tree.Stdout);
    }

    /// <summary><c>plugins/&lt;name&gt;.json</c>: directly in plugins/, ending in exactly ".json", with a name.</summary>
    public static bool IsEntryPath(string path) =>
        path.StartsWith("plugins/", StringComparison.Ordinal)
        && path.EndsWith(".json", StringComparison.Ordinal)
        && path.Length > "plugins/.json".Length
        && path.IndexOf('/', "plugins/".Length) < 0;

    /// <summary>The paths under plugins/ from <c>git diff -z --name-only</c>, entry files and strays alike.</summary>
    public static IReadOnlyList<string> ChangedPaths(string diffOutput) =>
        Names(diffOutput).Where(p => p.StartsWith("plugins/", StringComparison.Ordinal)).ToList();

    /// <summary>The ids (file name stems) of the entry files in <c>git ls-tree -z --name-only</c> output.</summary>
    public static IReadOnlyList<string> EntryIds(string lsTreeOutput) =>
        Names(lsTreeOutput).Where(IsEntryPath).Select(p => p["plugins/".Length..^".json".Length]).ToList();

    // -z: names come NUL-separated and exactly as they are. Without it git C-quotes a name that holds '"', '\' or a
    // control character, and the quoted name (starting with '"') would not start with plugins/ and go unchecked.
    internal static string[] DiffArguments(string baseRef) =>
        ["-c", "core.quotepath=false", "diff", "-z", "--name-only", "--no-renames", $"{baseRef}...HEAD", "--", "plugins/"];

    internal static readonly string[] LsTreeArguments =
        ["-c", "core.quotepath=false", "ls-tree", "-z", "--name-only", "HEAD", "plugins/"];

    // Nothing is trimmed: a space is part of a name.
    private static IEnumerable<string> Names(string text) =>
        text.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    // cat-file blob, not show: the bytes as stored, with no text conversion or filters in between.
    internal static string[] ShowArguments(string spec) => ["cat-file", "blob", spec];

    private async Task<ShowResult> ShowAsync(CancellationToken ct, string spec)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        var (exit, stdout, stderr) = await ProcessRunner.RunBytesAsync("git", [.. RepositoryArguments, .. ShowArguments(spec)], limit.Token, GitEnvironment);
        return ShowResult.Map(exit, stdout, stderr);
    }

    private string[] RepositoryArguments => repository is null ? [] : ["-C", repository];

    internal static readonly IReadOnlyDictionary<string, string> GitEnvironment =
        new Dictionary<string, string> { ["LC_ALL"] = "C", ["LANGUAGE"] = "C" };

    private async Task<(int ExitCode, string Stdout, string Stderr)> GitAsync(CancellationToken ct, params string[] args)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        // git's messages are read (a missing path is told from a failure), so they must come in one language.
        return await ProcessRunner.RunAsync("git", [.. RepositoryArguments, .. args], limit.Token, GitEnvironment);
    }
}
