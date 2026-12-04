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

/// <summary>Asks `gh repo view`, which uses the signed-in user's credentials.</summary>
public sealed class GhRepositoryInfo : IRepositoryInfo
{
    public async Task<string?> LicenseAsync(string repo, CancellationToken ct) =>
        ParseLicense(await ViewAsync(repo, "licenseInfo", ct));

    public async Task<string?> CanonicalNameAsync(string repo, CancellationToken ct) =>
        ParseNameWithOwner(await ViewAsync(repo, "nameWithOwner", ct));

    private static async Task<string> ViewAsync(string repo, string field, CancellationToken ct)
    {
        if (repo.StartsWith('-'))
            throw new InvalidOperationException("The repository must not start with \"-\".");

        (int ExitCode, string Stdout, string Stderr) result;
        try
        {
            result = await ProcessRunner.RunAsync("gh", ["repo", "view", repo, "--json", field], ct);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not run gh: {ex.Message}");
        }
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"gh repo view {repo} failed (exit code {result.ExitCode}): {result.Stderr.Trim()}");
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
                && doc.RootElement.TryGetProperty("licenseInfo", out var info)
                && info.ValueKind == JsonValueKind.Object
                && info.TryGetProperty("spdxId", out var id)
                && id.ValueKind == JsonValueKind.String
                && id.GetString() is { Length: > 0 } spdx
                && spdx != "NOASSERTION")
                return spdx;
            return null;
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("gh repo view gave output that is not JSON.");
        }
    }
}
