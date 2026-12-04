using System.ComponentModel;
using System.Text.Json;

namespace Ignis.PluginRegistry;

/// <summary>A file attached to a release. <see cref="Url"/> is its browser download address.</summary>
public sealed record ReleaseAsset(string Name, string Url, long Size);

/// <summary>What looking for a release's ZIP found: exactly one of <see cref="Asset"/> and <see cref="Problem"/> is set.</summary>
public sealed record ReleaseLookup(ReleaseAsset? Asset, string? Problem);

/// <summary>Callers pass values already checked by EntryRules (a repo as owner/name, a tag from the entry).</summary>
public interface IReleaseSource
{
    /// <summary>The release's single ZIP asset, or the reason there is none.</summary>
    Task<ReleaseLookup> FindZipAsync(string repo, string tag, CancellationToken ct);

    /// <summary>Downloads to <paramref name="path"/>; throws InvalidOperationException (and leaves no file) when the download fails, is larger than <paramref name="maxBytes"/> or takes too long.</summary>
    Task DownloadAsync(string url, string path, long maxBytes, CancellationToken ct);
}

/// <summary>Reads a release with `gh release view` and downloads its asset over HTTP.</summary>
public sealed class GhReleaseSource(HttpClient http) : IReleaseSource
{
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    public GhReleaseSource() : this(new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
    {
    }

    public async Task<ReleaseLookup> FindZipAsync(string repo, string tag, CancellationToken ct)
    {
        if (repo.StartsWith('-') || tag.StartsWith('-'))
            return new ReleaseLookup(null, "The repository or tag must not start with \"-\".");

        try
        {
            var (exit, stdout, stderr) = await ProcessRunner.RunAsync(
                "gh", ["release", "view", tag, "--repo", repo, "--json", "assets"], ct);
            if (exit != 0)
            {
                var detail = stderr.Trim();
                return new ReleaseLookup(null, $"gh release view failed (exit code {exit})" + (detail.Length > 0 ? $": {detail}" : "."));
            }
            return ParseLookup(stdout, repo, tag);
        }
        catch (Win32Exception ex)
        {
            return new ReleaseLookup(null, $"Could not run gh: {ex.Message}");
        }
    }

    public async Task DownloadAsync(string url, string path, long maxBytes, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(DownloadTimeout);
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"The download failed with status {(int)response.StatusCode} ({response.StatusCode}).");
            if (response.Content.Headers.ContentLength > maxBytes)
                throw TooLarge(maxBytes);

            await using var source = await response.Content.ReadAsStreamAsync(limit.Token);
            await using var target = File.Create(path);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, limit.Token)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    throw TooLarge(maxBytes);
                await target.WriteAsync(buffer.AsMemory(0, read), limit.Token);
            }
        }
        catch (Exception ex)
        {
            TryDelete(path);
            if (ex is InvalidOperationException)
                throw;
            if (ex is OperationCanceledException && ct.IsCancellationRequested)
                throw;
            if (ex is OperationCanceledException)
                throw new InvalidOperationException($"The download took longer than {DownloadTimeout.TotalMinutes:0} minutes.", ex);
            throw new InvalidOperationException($"The download failed: {ex.Message}", ex);
        }
    }

    private static InvalidOperationException TooLarge(long maxBytes) => new($"The download was larger than {maxBytes} bytes.");

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Picks the one asset whose name ends in .zip from `gh release view --json assets` output.</summary>
    internal static ReleaseLookup ParseLookup(string json, string repo, string tag)
    {
        const string Unreadable = "gh release view gave output that could not be read.";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("assets", out var assets)
                || assets.ValueKind != JsonValueKind.Array)
                return new ReleaseLookup(null, Unreadable);

            var zips = new List<JsonElement>();
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind == JsonValueKind.Object
                    && asset.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                    && name.GetString()!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    zips.Add(asset);
            }

            if (zips.Count == 0)
                return new ReleaseLookup(null, $"Release {tag} of {repo} has no .zip asset.");
            if (zips.Count > 1)
                return new ReleaseLookup(null, $"Release {tag} of {repo} has {zips.Count} .zip assets; attach exactly one.");

            var zip = zips[0];
            var url = zip.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            if (string.IsNullOrEmpty(url)
                || !zip.TryGetProperty("size", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var size))
                return new ReleaseLookup(null, Unreadable);

            return new ReleaseLookup(new ReleaseAsset(zip.GetProperty("name").GetString()!, url, size), null);
        }
        catch (JsonException)
        {
            return new ReleaseLookup(null, Unreadable);
        }
    }
}
