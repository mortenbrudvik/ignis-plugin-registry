using System.ComponentModel;
using System.Text.Json;

namespace Ignis.PluginRegistry;

/// <summary>A file attached to a release. <see cref="Url"/> is its browser download address.</summary>
public sealed record ReleaseAsset(string Name, string Url, long Size);

public interface IReleaseSource
{
    /// <summary>The release's single ZIP asset, or null when the release has none, has several, or cannot be read.</summary>
    Task<ReleaseAsset?> FindZipAsync(string repo, string tag, CancellationToken ct);

    Task DownloadAsync(string url, string path, CancellationToken ct);
}

/// <summary>Reads a release with `gh release view` and downloads its asset over HTTP.</summary>
public sealed class GhReleaseSource : IReleaseSource
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public async Task<ReleaseAsset?> FindZipAsync(string repo, string tag, CancellationToken ct)
    {
        try
        {
            var (exit, stdout, _) = await ProcessRunner.RunAsync(
                "gh", ["release", "view", tag, "--repo", repo, "--json", "assets"], ct);
            return exit == 0 ? ParseZipAsset(stdout) : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    public async Task DownloadAsync(string url, string path, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = File.Create(path);
        await source.CopyToAsync(target, ct);
    }

    /// <summary>Picks the one asset whose name ends in .zip from `gh release view --json assets` output; null when there is not exactly one.</summary>
    internal static ReleaseAsset? ParseZipAsset(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("assets", out var assets)
                || assets.ValueKind != JsonValueKind.Array)
                return null;

            ReleaseAsset? found = null;
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object
                    || !asset.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
                    || !name.GetString()!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (found is not null)
                    return null;

                var url = asset.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                var size = asset.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var n) ? n : 0;
                if (string.IsNullOrEmpty(url))
                    return null;
                found = new ReleaseAsset(name.GetString()!, url, size);
            }
            return found;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
