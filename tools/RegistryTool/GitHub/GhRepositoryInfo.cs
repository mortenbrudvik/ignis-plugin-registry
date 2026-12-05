using System.Text.Json;

namespace Ignis.PluginRegistry;

/// <summary>What the registry asks GitHub about a repository besides its releases.</summary>
public interface IRepositoryInfo
{
    /// <summary>The repository's SPDX license identifier, or null when GitHub recognises none.</summary>
    Task<string?> LicenseAsync(string repo, CancellationToken ct);

    /// <summary>The repository's <c>owner/name</c> as GitHub spells it (letter case, and the new name after a rename), or null when GitHub gives none.</summary>
    Task<string?> CanonicalNameAsync(string repo, CancellationToken ct);
}

/// <summary>Asks GitHub through `gh`, which uses the signed-in user's credentials.</summary>
public sealed partial class GhRepositoryInfo : IRepositoryInfo
{
    // The REST endpoint, not `gh repo view --json licenseInfo`: that one gives the license's key and name but no SPDX id.
    public async Task<string?> LicenseAsync(string repo, CancellationToken ct) =>
        ParseLicense(await GhAsync(LicenseArguments(repo), $"gh api repos/{repo}", ct));

    public async Task<string?> CanonicalNameAsync(string repo, CancellationToken ct) =>
        ParseNameWithOwner(await ViewAsync(repo, "nameWithOwner", ct));

    /// <summary>
    /// The arguments for <c>gh api repos/&lt;owner&gt;/&lt;name&gt;</c>. The repository becomes part of a URL path, so it must
    /// be exactly one owner and one name, in the characters GitHub allows (so neither can be "." or "..").
    /// </summary>
    internal static string[] LicenseArguments(string repo)
    {
        var parts = repo.Split('/');
        if (parts.Length != 2 || !GitHubOwner().IsMatch(parts[0]) || !GitHubName().IsMatch(parts[1])
            || parts[1] is "." or "..")
            throw new InvalidOperationException($"\"{repo}\" is not a repository's owner/name.");
        return ["api", $"repos/{repo}"];
    }

    // An owner (user or organisation) is letters, digits and hyphens, not starting with a hyphen; a name may also hold '.' and '_'.
    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9-]{0,38}\z")]
    private static partial System.Text.RegularExpressions.Regex GitHubOwner();

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}\z")]
    private static partial System.Text.RegularExpressions.Regex GitHubName();

    private static async Task<string> ViewAsync(string repo, string field, CancellationToken ct)
    {
        if (repo.StartsWith('-'))
            throw new InvalidOperationException("The repository must not start with \"-\".");
        return await GhAsync(["repo", "view", repo, "--json", field], $"gh repo view {repo}", ct);
    }

    private static async Task<string> GhAsync(string[] args, string what, CancellationToken ct)
    {
        (int ExitCode, string Stdout, string Stderr) result;
        try
        {
            result = await ProcessRunner.RunAsync("gh", args, ct);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not run gh: {ex.Message}");
        }
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"{what} failed (exit code {result.ExitCode}): {result.Stderr.Trim()}");
        return result.Stdout;
    }

    internal static string? ParseNameWithOwner(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("nameWithOwner", out var name)
                && name.ValueKind == JsonValueKind.String
                && name.GetString() is { Length: > 0 } value
                ? value
                : null;
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("gh repo view gave output that is not JSON.");
        }
    }

    internal static string? ParseLicense(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("license", out var info)
                && info.ValueKind == JsonValueKind.Object
                && info.TryGetProperty("spdx_id", out var id)
                && id.ValueKind == JsonValueKind.String
                && id.GetString() is { Length: > 0 } spdx
                && spdx != "NOASSERTION")
                return spdx;
            return null;
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("gh gave output that is not JSON.");
        }
    }
}
