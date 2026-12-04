using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Shouldly;

namespace Ignis.PluginRegistry;

public class AddVersionTests
{
    private static readonly IReadOnlyCollection<string> None = [];

    private const string PluginJson =
        """{ "id": "acme.weather", "name": "Weather", "description": "Shows the weather.", "version": "0.3.0", "author": "Acme", "keyword": "wx", "protocolVersion": 1, "minIgnisVersion": "1.20.0", "run": { "command": "weather.exe" }, "permissions": ["network"], "settings": [ { "key": "city", "type": "string", "label": "City" } ] }""";

    private static byte[] ZipBytes(string pluginJson = PluginJson)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in new[] { ("plugin.json", pluginJson), ("weather.exe", "x") })
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(Encoding.UTF8.GetBytes(content));
            }
        }
        return ms.ToArray();
    }

    private static string Url(string version) =>
        $"https://github.com/acme/ignis-weather/releases/download/v{version}/acme.weather-{version}.zip";

    private static ManifestSnapshot Snapshot() =>
        new("Weather", "Shows the weather.", "Acme", "wx", 1, "1.20.0", ["network"], false, false, false, ["string"]);

    private static EntryVersion Listed(string version, string? withdrawn = null) => new(
        version, "v" + version, new string('a', 40), Url(version), new string('1', 64), 10, "2026-11-01", withdrawn, Snapshot());

    private static RegistryEntry Existing(params EntryVersion[] versions) =>
        new("acme.weather", "acme/ignis-weather", "Apache-2.0", null, versions);

    private sealed class FakeReleases(byte[] zip, string? problem = null, bool failDownload = false) : IReleaseSource
    {
        public long LastMax { get; private set; }
        public string? DownloadedTo { get; private set; }
        public string? AskedRepo { get; private set; }

        // GitHub writes the download url with the repository's own spelling of its name, as the fake does.
        public Task<ReleaseLookup> FindZipAsync(string repo, string tag, CancellationToken ct)
        {
            AskedRepo = repo;
            return Task.FromResult(problem is not null
                ? new ReleaseLookup(null, problem)
                : new ReleaseLookup(new ReleaseAsset("acme.weather-0.3.0.zip",
                    $"https://github.com/{repo}/releases/download/v0.3.0/acme.weather-0.3.0.zip", zip.Length), null));
        }

        public Task DownloadAsync(string url, string path, long maxBytes, CancellationToken ct)
        {
            LastMax = maxBytes;
            DownloadedTo = path;
            if (failDownload) throw new InvalidOperationException("The download failed.");
            File.WriteAllBytes(path, zip);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAttestations(AttestationResult result) : IAttestationVerifier
    {
        public string? AskedRepo { get; private set; }

        public Task<AttestationResult> VerifyAsync(string zipPath, string repo, CancellationToken ct)
        {
            AskedRepo = repo;
            return Task.FromResult(result);
        }
    }

    private sealed class FakeRepoInfo(string? license, string? canonical = "acme/ignis-weather") : IRepositoryInfo
    {
        public int Calls { get; private set; }
        public string? LicenseAskedFor { get; private set; }

        public Task<string?> LicenseAsync(string repo, CancellationToken ct)
        {
            Calls++;
            LicenseAskedFor = repo;
            return Task.FromResult(license);
        }

        public Task<string?> CanonicalNameAsync(string repo, CancellationToken ct) => Task.FromResult(canonical);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly FixedTime Today = new(new DateTimeOffset(2026, 12, 4, 23, 30, 0, TimeSpan.FromHours(-5)));

    private static AttestationResult Good(string commit = "b", string tag = "v0.3.0") =>
        new(true, new string(commit[0], 40), "refs/tags/" + tag, null);

    private static Task<RegistryEntry> Run(RegistryEntry? existing = null, byte[]? zip = null, AttestationResult? att = null,
        FakeRepoInfo? info = null, string tag = "v0.3.0", string? lookupProblem = null, bool failDownload = false,
        FakeReleases? releases = null) =>
        AddVersion.RunAsync("acme/ignis-weather", tag, existing, None,
            releases ?? new FakeReleases(zip ?? ZipBytes(), lookupProblem, failDownload),
            new FakeAttestations(att ?? Good()), info ?? new FakeRepoInfo("MIT"), Today, CancellationToken.None);

    private static async Task<string> Failure(Task<RegistryEntry> run) =>
        (await Should.ThrowAsync<InvalidOperationException>(run)).Message;

    [Fact]
    public async Task Builds_a_new_entry_from_a_release()
    {
        var zip = ZipBytes();
        var releases = new FakeReleases(zip);
        var entry = await Run(zip: zip, releases: releases);

        entry.Id.ShouldBe("acme.weather");
        entry.Repo.ShouldBe("acme/ignis-weather");
        entry.License.ShouldBe("MIT");
        entry.Withdrawn.ShouldBeNull();
        var v = entry.Versions.ShouldHaveSingleItem();
        v.Version.ShouldBe("0.3.0");
        v.Tag.ShouldBe("v0.3.0");
        v.Url.ShouldBe(Url("0.3.0"));
        v.Sha256.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(zip)));
        v.Size.ShouldBe(zip.Length);
        v.Added.ShouldBe("2026-12-05"); // 23:30 at UTC-5 is already the 5th in UTC
        v.Withdrawn.ShouldBeNull();
        v.Manifest.ShouldBe(Snapshot());
        releases.LastMax.ShouldBe(zip.Length);
        File.Exists(releases.DownloadedTo!).ShouldBeFalse();
        Directory.Exists(Path.GetDirectoryName(releases.DownloadedTo!)).ShouldBeFalse();
    }

    [Fact]
    public async Task Adds_to_an_existing_entry_newest_first()
    {
        var existing = Existing(Listed("0.2.0"), Listed("0.1.0"));
        var entry = await Run(existing);

        entry.Versions.Select(v => v.Version).ShouldBe(["0.3.0", "0.2.0", "0.1.0"]);
        entry.Versions.Skip(1).ShouldBe(existing.Versions);
    }

    [Fact]
    public async Task Existing_entry_keeps_its_license_and_is_not_asked()
    {
        var info = new FakeRepoInfo("MIT");
        var entry = await Run(Existing(Listed("0.2.0")), info: info);

        entry.License.ShouldBe("Apache-2.0");
        info.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task Refuses_a_version_already_listed()
    {
        var message = await Failure(Run(Existing(Listed("0.3.0"))));
        message.ShouldContain("0.3.0");
        message.ShouldContain("already");
    }

    [Fact]
    public async Task Refuses_a_version_older_than_the_newest_listed()
    {
        var message = await Failure(Run(Existing(Listed("0.10.0"), Listed("0.2.0"))));
        message.ShouldContain("0.10.0");
    }

    [Fact]
    public async Task Refuses_when_the_package_fails_the_rules()
    {
        var zip = ZipBytes(PluginJson.Replace("\"protocolVersion\": 1", "\"protocolVersion\": 7"));
        var problems = PackageRules.Check(new MemoryStream(zip)).Problems;
        problems.ShouldNotBeEmpty();

        var message = await Failure(Run(zip: zip));
        foreach (var p in problems) message.ShouldContain(p);
    }

    [Fact]
    public async Task Commit_comes_from_the_attestation()
    {
        var entry = await Run(att: Good(commit: "c"));
        entry.Versions[0].Commit.ShouldBe(new string('c', 40));
    }

    [Fact]
    public async Task Refuses_a_withdrawn_entry()
    {
        var existing = Existing(Listed("0.2.0")) with { Withdrawn = "abandoned" };
        (await Failure(Run(existing))).ShouldContain("withdrawn");
    }

    [Fact]
    public async Task Refuses_a_package_with_another_id()
    {
        var zip = ZipBytes(PluginJson.Replace("acme.weather", "acme.other"));
        var message = await Failure(Run(Existing(Listed("0.2.0")), zip));
        message.ShouldContain("acme.other");
        message.ShouldContain("acme.weather");
    }

    [Fact]
    public async Task Refuses_a_package_whose_version_is_not_the_tag()
    {
        var message = await Failure(Run(tag: "v0.4.0"));
        message.ShouldContain("0.3.0");
        message.ShouldContain("v0.4.0");
    }

    [Fact]
    public async Task Refuses_an_attestation_for_another_ref()
    {
        var message = await Failure(Run(att: Good(tag: "v0.9.0")));
        message.ShouldContain("refs/tags/v0.9.0");
        message.ShouldContain("refs/tags/v0.3.0");
    }

    [Fact]
    public async Task Refuses_an_unverified_attestation_with_its_problem()
    {
        var message = await Failure(Run(att: new AttestationResult(false, null, null, "no attestation found")));
        message.ShouldContain("no attestation found");
    }

    [Fact]
    public async Task Refuses_a_new_entry_without_a_license()
    {
        var message = await Failure(Run(info: new FakeRepoInfo(null)));
        message.ShouldContain("LICENSE");
    }

    [Fact]
    public async Task Release_lookup_and_download_failures_are_reported()
    {
        (await Failure(Run(lookupProblem: "No release has the tag v0.3.0."))).ShouldContain("No release has the tag v0.3.0.");
        (await Failure(Run(failDownload: true))).ShouldContain("The download failed.");
    }

    // add-version takes the repository's name as GitHub spells it, whatever the author typed.

    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("registry-add").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }

    [Fact]
    public async Task The_repo_is_used_as_github_spells_it()
    {
        using var plugins = new Folder();
        var releases = new FakeReleases(ZipBytes());
        var attestations = new FakeAttestations(Good());
        var info = new FakeRepoInfo("MIT", canonical: "Acme/Ignis-Weather");

        var entry = await AddVersion.RunInFolderAsync(plugins.Path, "acme/IGNIS-weather", "v0.3.0",
            releases, attestations, info, Today, CancellationToken.None);

        entry.Repo.ShouldBe("Acme/Ignis-Weather");
        entry.Versions[0].Url.ShouldStartWith("https://github.com/Acme/Ignis-Weather/");
        releases.AskedRepo.ShouldBe("Acme/Ignis-Weather");
        attestations.AskedRepo.ShouldBe("Acme/Ignis-Weather");
        info.LicenseAskedFor.ShouldBe("Acme/Ignis-Weather");
    }

    [Fact]
    public async Task An_existing_entry_is_found_by_the_canonical_name()
    {
        using var plugins = new Folder();
        File.WriteAllText(System.IO.Path.Combine(plugins.Path, "acme.weather.json"), EntryJson.Write(Existing(Listed("0.2.0"))));

        var entry = await AddVersion.RunInFolderAsync(plugins.Path, "ACME/Ignis-Weather", "v0.3.0",
            new FakeReleases(ZipBytes()), new FakeAttestations(Good()), new FakeRepoInfo("MIT"), Today, CancellationToken.None);

        entry.Repo.ShouldBe("acme/ignis-weather");
        entry.Versions.Select(v => v.Version).ShouldBe(["0.3.0", "0.2.0"]);
    }

    [Fact]
    public async Task A_repo_github_gives_no_name_for_is_refused()
    {
        using var plugins = new Folder();

        var message = await Failure(AddVersion.RunInFolderAsync(plugins.Path, "acme/ignis-weather", "v0.3.0",
            new FakeReleases(ZipBytes()), new FakeAttestations(Good()), new FakeRepoInfo("MIT", canonical: null), Today, CancellationToken.None));

        message.ShouldContain("acme/ignis-weather");
    }

    [Fact]
    public void Name_with_owner_is_read_from_gh_output()
    {
        GhRepositoryInfo.ParseNameWithOwner("""{"nameWithOwner":"Acme/Ignis-Weather"}""").ShouldBe("Acme/Ignis-Weather");
        GhRepositoryInfo.ParseNameWithOwner("""{}""").ShouldBeNull();
        GhRepositoryInfo.ParseNameWithOwner("""{"nameWithOwner":""}""").ShouldBeNull();
        Should.Throw<InvalidOperationException>(() => GhRepositoryInfo.ParseNameWithOwner("not json"));
    }
}
