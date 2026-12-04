using System.Text.Json;

namespace Ignis.PluginRegistry;

/// <summary>What the registry asks GitHub about a repository besides its releases.</summary>
public interface IRepositoryInfo
{
    /// <summary>The repository's SPDX license identifier, or null when GitHub recognises none.</summary>
    Task<string?> LicenseAsync(string repo, CancellationToken ct);
}

/// <summary>Asks `gh repo view`, which uses the signed-in user's credentials.</summary>
public sealed class GhRepositoryInfo : IRepositoryInfo
{
    public async Task<string?> LicenseAsync(string repo, CancellationToken ct)
    {
        if (repo.StartsWith('-'))
            throw new InvalidOperationException("The repository must not start with \"-\".");

        (int ExitCode, string Stdout, string Stderr) result;
        try
        {
            result = await ProcessRunner.RunAsync("gh", ["repo", "view", repo, "--json", "licenseInfo"], ct);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not run gh: {ex.Message}");
        }
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"gh repo view {repo} failed (exit code {result.ExitCode}): {result.Stderr.Trim()}");
        return ParseLicense(result.Stdout);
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
