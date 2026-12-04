using System.Globalization;

namespace Ignis.PluginRegistry;

/// <summary>
/// Turns a plugin's GitHub release into a registry entry: downloads the ZIP, checks it, verifies its attestation
/// and adds the version. Every refusal is an <see cref="InvalidOperationException"/> with one sentence an author can act on.
/// </summary>
public static class AddVersion
{
    /// <summary>
    /// add-version as the command runs it: the repository's name is taken as GitHub spells it, the entry that names it
    /// is looked up in <paramref name="pluginsDir"/>, and the version is added. Nothing is written.
    /// </summary>
    public static async Task<RegistryEntry> RunInFolderAsync(
        string pluginsDir, string repo, string tag,
        IReleaseSource releases, IAttestationVerifier attestations, IRepositoryInfo repoInfo,
        TimeProvider time, CancellationToken ct)
    {
        var canonical = await repoInfo.CanonicalNameAsync(repo, ct)
            ?? throw new InvalidOperationException($"GitHub gave no name for the repository {repo}; check that it exists and is public.");
        var (existing, otherIds) = EntryFolder.Lookup(pluginsDir, canonical);
        return await RunAsync(canonical, tag, existing, otherIds, releases, attestations, repoInfo, time, ct);
    }

    public static async Task<RegistryEntry> RunAsync(
        string repo, string tag, RegistryEntry? existing, IReadOnlyCollection<string> otherIds,
        IReleaseSource releases, IAttestationVerifier attestations, IRepositoryInfo repoInfo,
        TimeProvider time, CancellationToken ct)
    {
        if (existing?.Withdrawn is not null)
            throw new InvalidOperationException($"{existing.Id} is withdrawn from the registry ({existing.Withdrawn}); it takes no new versions.");

        var lookup = await releases.FindZipAsync(repo, tag, ct);
        if (lookup.Asset is not { } asset)
            throw new InvalidOperationException(lookup.Problem ?? $"No ZIP was found in the release {tag} of {repo}.");

        var folder = Path.Combine(Path.GetTempPath(), "registry-add-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "plugin.zip");
            try
            {
                await releases.DownloadAsync(asset.Url, path, asset.Size, ct);
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException($"Could not download {asset.Url}: {ex.Message}");
            }

            var length = new FileInfo(path).Length;
            if (length != asset.Size)
                throw new InvalidOperationException($"{asset.Name} is {length} bytes but GitHub lists it as {asset.Size}.");
            var sha256 = await FileHash.Sha256Async(path, ct);

            PackageResult package;
            await using (var stream = File.OpenRead(path))
                package = PackageRules.Check(stream);
            if (package.Problems.Count > 0 || package.Id is null || package.Version is null || package.Manifest is null)
                throw new InvalidOperationException($"{asset.Name} breaks the package rules: {string.Join(" ", package.Problems)}");

            var expectedVersion = tag.StartsWith('v') ? tag[1..] : tag;
            if (package.Version != expectedVersion)
                throw new InvalidOperationException($"The package's version is {package.Version} but the tag is {tag}; tag the release v{package.Version}.");
            if (existing is not null && package.Id != existing.Id)
                throw new InvalidOperationException($"The package's id is \"{package.Id}\" but {repo} is listed as \"{existing.Id}\".");

            if (existing is not null)
                CheckNewer(existing, package.Version);

            var attestation = await attestations.VerifyAsync(path, repo, ct);
            if (!attestation.Verified || attestation.Commit is null)
                throw new InvalidOperationException($"The attestation could not be verified: {attestation.Problem ?? "no reason given"}");
            var expectedRef = "refs/tags/" + tag;
            if (attestation.Ref != expectedRef)
                throw new InvalidOperationException($"The attested ref is {attestation.Ref ?? "missing"} but it must be {expectedRef}; build the release from its tag.");

            var version = new EntryVersion(
                package.Version, tag, attestation.Commit, asset.Url, sha256, length,
                time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null, package.Manifest);

            RegistryEntry result;
            if (existing is not null)
                result = existing with { Versions = [version, .. existing.Versions] };
            else
            {
                var license = await repoInfo.LicenseAsync(repo, ct)
                    ?? throw new InvalidOperationException($"{repo} has no license GitHub recognises; add a LICENSE file to the repository.");
                result = new RegistryEntry(package.Id, repo, license, null, [version]);
            }

            var problems = EntryRules.Check(result, $"{result.Id}.json", otherIds, existing);
            if (problems.Count > 0)
                throw new InvalidOperationException($"The entry would break the registry rules: {string.Join(" ", problems)}");
            return result;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void CheckNewer(RegistryEntry existing, string version)
    {
        if (existing.Versions.Any(v => v.Version == version))
            throw new InvalidOperationException($"Version {version} is already listed for {existing.Id}.");

        if (!Version.TryParse(version, out var candidate))
            throw new InvalidOperationException($"\"{version}\" is not a version number.");
        var newest = existing.Versions
            .Select(v => Version.TryParse(v.Version, out var parsed) ? parsed : null)
            .OfType<Version>()
            .DefaultIfEmpty()
            .Max();
        if (newest is not null && candidate <= newest)
            throw new InvalidOperationException($"Version {version} is not newer than {newest}, the newest listed for {existing.Id}.");
    }
}
