namespace Ignis.PluginRegistry;

/// <summary>What checking one entry found. <see cref="SummaryMarkdown"/> is for the registry owner, who reviews what a pull request adds.</summary>
public sealed record CheckReport(IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, string SummaryMarkdown);

/// <summary>
/// Checks an entry file as a pull request changes it: the entry's own rules, then every version it adds is
/// downloaded and compared with what the entry says about it. The entry is written by a stranger, so nothing in it is trusted.
/// </summary>
public sealed class EntryChecker(IReleaseSource releases, IAttestationVerifier attestations, IRepositoryInfo repoInfo)
{
    public async Task<CheckReport> CheckAsync(
        RegistryEntry entry, string fileName, RegistryEntry? onMain, IReadOnlyCollection<string> otherIds, CancellationToken ct,
        IReadOnlyList<string>? fileProblems = null)
    {
        var file = $"plugins/{fileName}";
        var problems = new List<string>(EntryRules.Check(entry, fileName, otherIds, onMain));
        var warnings = new List<string>();

        if (onMain is not null && onMain.Repo != entry.Repo)
            warnings.Add($"{file}: the repo changed from {onMain.Repo} to {entry.Repo}; check that the same people own it.");

        var withdrawals = Withdrawals.Changes(entry, onMain);
        warnings.AddRange(withdrawals.Select(w => w.Warning(file)).OfType<string>());

        var newVersions = entry.Versions
            .Where(v => onMain is null || onMain.Versions.All(o => o.Version != v.Version))
            .ToList();

        // The verified attestation of each new version, by version: the summary names the workflow that signed it.
        var attested = new Dictionary<string, AttestationResult>(StringComparer.Ordinal);

        // An entry that breaks its own rules is not worth a download: its url and size can't be trusted.
        if (problems.Count == 0)
        {
            foreach (var version in newVersions)
            {
                try
                {
                    problems.AddRange(await CheckVersionAsync(entry, version, file, attested, ct));
                }
                catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
                {
                    // Whatever a stranger's package or the network does, it is a finding, not a crash.
                    problems.Add($"{file}: version {version.Version}: checking {version.Url} failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        // A new plugin: the license GitHub recognises, beside the entry's (an update keeps the license it was listed with).
        string? gitHubLicense = null;
        if (onMain is null && problems.Count == 0)
            gitHubLicense = await GitHubLicenseAsync(entry, file, warnings, ct);

        // Problems with the file itself (its form) don't stop the download: the author sees every finding at once.
        problems.AddRange(fileProblems ?? []);

        var summary = ReviewSummary.Build(entry, onMain, newVersions, new ReviewFacts(withdrawals, attested, gitHubLicense), problems, warnings);
        return new CheckReport(problems, warnings, summary);
    }

    /// <summary>What GitHub says the repository's license is, as the summary shows it; a difference is a warning.</summary>
    private async Task<string> GitHubLicenseAsync(RegistryEntry entry, string file, List<string> warnings, CancellationToken ct)
    {
        string? license;
        try
        {
            license = await repoInfo.LicenseAsync(entry.Repo, ct);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            warnings.Add($"{file}: the license GitHub recognises for {entry.Repo} could not be read: {ex.Message}");
            return "could not be read";
        }

        if (license is null)
        {
            warnings.Add($"{file}: GitHub recognises no license for {entry.Repo}; the entry says {entry.License}.");
            return "none recognised";
        }
        if (license != entry.License)
            warnings.Add($"{file}: the license is {entry.License} in the entry, but GitHub recognises {license} for {entry.Repo}.");
        return license;
    }

    private async Task<List<string>> CheckVersionAsync(
        RegistryEntry entry, EntryVersion version, string file, Dictionary<string, AttestationResult> attested, CancellationToken ct)
    {
        var problems = new List<string>();
        var at = $"{file}: version {version.Version}";
        var folder = Path.Combine(Path.GetTempPath(), "registry-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "plugin.zip");
            try
            {
                await releases.DownloadAsync(version.Url, path, version.Size, ct);
            }
            catch (InvalidOperationException ex)
            {
                problems.Add($"{at}: could not download {version.Url}: {ex.Message}");
                return problems;
            }

            var length = new FileInfo(path).Length;
            if (length != version.Size)
                problems.Add($"{at}: size is {version.Size} in the entry but the file {FileName(version.Url)} is {length} bytes.");

            var actual = await FileHash.Sha256Async(path, ct);
            if (actual != version.Sha256)
                problems.Add($"{at}: sha256 of {FileName(version.Url)} is {actual} but the entry says {version.Sha256}.");

            PackageResult package;
            await using (var stream = File.OpenRead(path))
                package = PackageRules.Check(stream);
            problems.AddRange(package.Problems.Select(p => $"{at}: {p}"));

            if (package.Id is not null && package.Id != entry.Id)
                problems.Add($"{at}: the package's id is \"{package.Id}\" but the entry's id is \"{entry.Id}\".");
            if (package.Version is not null && package.Version != version.Version)
                problems.Add($"{at}: the package's version is \"{package.Version}\" but the entry says \"{version.Version}\".");
            if (package.Manifest is { } manifest)
            {
                var differing = DifferingFields(version.Manifest, manifest);
                if (differing.Count > 0)
                    problems.Add($"{at}: the manifest in the entry differs from the package's plugin.json in {string.Join(", ", differing)}.");
            }

            var attestation = await attestations.VerifyAsync(path, entry.Repo, ct);
            if (!attestation.Verified)
                problems.Add($"{at}: the attestation could not be verified: {attestation.Problem ?? "no reason given"}");
            else
            {
                attested[version.Version] = attestation;
                if (attestation.Commit != version.Commit)
                    problems.Add($"{at}: the attested commit is {attestation.Commit ?? "missing"} but the entry says {version.Commit}.");
                var expectedRef = "refs/tags/" + version.Tag;
                if (attestation.Ref != expectedRef)
                    problems.Add($"{at}: the attested ref is {attestation.Ref ?? "missing"} but it must be {expectedRef}.");
            }
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return problems;
    }

    private static string FileName(string url) => url[(url.LastIndexOf('/') + 1)..];

    private static List<string> DifferingFields(ManifestSnapshot entry, ManifestSnapshot zip)
    {
        var fields = new List<string>();
        if (entry.Name != zip.Name) fields.Add("name");
        if (entry.Description != zip.Description) fields.Add("description");
        if (entry.Author != zip.Author) fields.Add("author");
        if (entry.Keyword != zip.Keyword) fields.Add("keyword");
        if (entry.ProtocolVersion != zip.ProtocolVersion) fields.Add("protocolVersion");
        if (entry.MinIgnisVersion != zip.MinIgnisVersion) fields.Add("minIgnisVersion");
        if (!entry.Permissions.SequenceEqual(zip.Permissions)) fields.Add("permissions");
        if (entry.Global != zip.Global) fields.Add("global");
        if (entry.Fallback != zip.Fallback) fields.Add("fallback");
        if (entry.ItemSource != zip.ItemSource) fields.Add("itemSource");
        if (!entry.SettingTypes.SequenceEqual(zip.SettingTypes)) fields.Add("settingTypes");
        return fields;
    }
}
