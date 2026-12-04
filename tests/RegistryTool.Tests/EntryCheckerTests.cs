using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Shouldly;

namespace Ignis.PluginRegistry;

public class EntryCheckerTests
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

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static ManifestSnapshot Snapshot() =>
        new("Weather", "Shows the weather.", "Acme", "wx", 1, "1.20.0", ["network"], false, false, false, ["string"]);

    private static EntryVersion VersionFor(byte[] zip, string version = "0.3.0", string commit = "b") => new(
        version, "v" + version, new string(commit[0], 40),
        $"https://github.com/acme/ignis-weather/releases/download/v{version}/acme.weather-{version}.zip",
        Sha(zip), zip.Length, "2026-12-04", null, Snapshot());

    private static RegistryEntry EntryOf(params EntryVersion[] v) =>
        new("acme.weather", "acme/ignis-weather", "MIT", null, v);

    private sealed class FakeReleases(byte[] zip) : IReleaseSource
    {
        public List<string> Downloads { get; } = [];
        public long LastMax { get; private set; }
        public bool Fail { get; set; }
        public Exception? Throws { get; set; }

        public Task<ReleaseLookup> FindZipAsync(string repo, string tag, CancellationToken ct) =>
            Task.FromResult(new ReleaseLookup(null, "not used"));

        public Task DownloadAsync(string url, string path, long maxBytes, CancellationToken ct)
        {
            Downloads.Add(url);
            LastMax = maxBytes;
            if (Throws is not null) throw Throws;
            if (Fail) throw new InvalidOperationException("The download failed.");
            File.WriteAllBytes(path, zip);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAttestations(AttestationResult result, Exception? throws = null) : IAttestationVerifier
    {
        public Task<AttestationResult> VerifyAsync(string zipPath, string repo, CancellationToken ct) =>
            throws is null ? Task.FromResult(result) : throw throws;
    }

    private const string Signer = "https://github.com/acme/ignis-weather/.github/workflows/release.yml@refs/tags/v0.3.0";

    private static AttestationResult Good(string commit = "b", string? signer = Signer) =>
        new(true, new string(commit[0], 40), "refs/tags/v0.3.0", null, signer);

    [Fact]
    public async Task Summary_names_the_workflow_that_signed_the_attestation_as_text()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip);

        report.Problems.ShouldBeEmpty();
        report.SummaryMarkdown.ShouldContain(
            "- Built by: https:/\u200B/github.com/acme/ignis-weather/.github/workflows/release.yml@\u200Brefs/tags/v0.3.0\n");
        report.SummaryMarkdown.ShouldNotContain(Signer);
    }

    [Fact]
    public async Task A_signer_workflow_is_escaped()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, Good(signer: "[x](http://evil.example) <b>"));

        report.SummaryMarkdown.ShouldNotContain("[x](http://evil");
        report.SummaryMarkdown.ShouldNotContain("<b>");
    }

    [Fact]
    public async Task A_missing_signer_workflow_says_so()
    {
        var zip = ZipBytes();
        (await Run(EntryOf(VersionFor(zip)), zip, Good(signer: null))).SummaryMarkdown.ShouldContain("- Built by: not named in the attestation\n");
    }

    private sealed class FakeRepoInfo(string? license = "MIT", Exception? throws = null) : IRepositoryInfo
    {
        public int Calls { get; private set; }

        public Task<string?> LicenseAsync(string repo, CancellationToken ct)
        {
            Calls++;
            return throws is null ? Task.FromResult(license) : throw throws;
        }

        public Task<string?> CanonicalNameAsync(string repo, CancellationToken ct) => Task.FromResult<string?>(repo);
    }

    private static Task<CheckReport> Run(RegistryEntry entry, byte[]? zip = null, AttestationResult? att = null,
        RegistryEntry? onMain = null, FakeReleases? releases = null, Exception? attestationThrows = null, FakeRepoInfo? info = null) =>
        new EntryChecker(releases ?? new FakeReleases(zip ?? ZipBytes()), new FakeAttestations(att ?? Good(), attestationThrows), info ?? new FakeRepoInfo())
            .CheckAsync(entry, "acme.weather.json", onMain, None, CancellationToken.None);

    // A new plugin: the reviewer sees the license GitHub recognises beside the one the entry names.

    [Fact]
    public async Task A_new_entry_shows_githubs_license_beside_its_own()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip);

        report.Warnings.ShouldBeEmpty();
        report.SummaryMarkdown.ShouldContain("License: MIT \\(GitHub: MIT\\)\n");
    }

    [Fact]
    public async Task A_new_entry_whose_license_differs_from_githubs_is_a_warning()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, info: new FakeRepoInfo("Apache-2.0"));

        report.Problems.ShouldBeEmpty();
        report.SummaryMarkdown.ShouldContain("License: MIT \\(GitHub: Apache-2.0\\)\n");
        report.Warnings.ShouldHaveSingleItem().ShouldBe(
            "plugins/acme.weather.json: the license is MIT in the entry, but GitHub recognises Apache-2.0 for acme/ignis-weather.");
    }

    [Fact]
    public async Task A_new_entry_whose_repo_has_no_license_github_recognises_is_a_warning()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, info: new FakeRepoInfo(null));

        report.SummaryMarkdown.ShouldContain("License: MIT \\(GitHub: none recognised\\)\n");
        report.Warnings.ShouldHaveSingleItem().ShouldContain("GitHub recognises no license for acme/ignis-weather");
    }

    [Fact]
    public async Task A_license_lookup_that_fails_is_a_warning()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, info: new FakeRepoInfo(throws: new InvalidOperationException("gh repo view failed")));

        report.Problems.ShouldBeEmpty();
        report.Warnings.ShouldHaveSingleItem().ShouldContain("gh repo view failed");
        report.SummaryMarkdown.ShouldContain("License: MIT \\(GitHub: could not be read\\)\n");
    }

    [Fact]
    public async Task An_existing_entry_is_not_asked_about_its_license()
    {
        var zip = ZipBytes();
        var old = VersionFor(zip, "0.2.0", "a");
        var info = new FakeRepoInfo("Apache-2.0");
        var report = await Run(EntryOf(old, VersionFor(zip)), zip, onMain: EntryOf(old), info: info);

        info.Calls.ShouldBe(0);
        report.Warnings.ShouldBeEmpty();
        report.SummaryMarkdown.ShouldContain("License: MIT\n");
    }

    [Fact]
    public async Task New_version_is_downloaded_and_checked()
    {
        var zip = ZipBytes();
        var releases = new FakeReleases(zip);
        var report = await Run(EntryOf(VersionFor(zip)), zip, releases: releases);

        report.Problems.ShouldBeEmpty();
        releases.Downloads.Count.ShouldBe(1);
        releases.LastMax.ShouldBe(zip.Length);
    }

    [Fact]
    public async Task Size_mismatch_is_a_problem()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip) with { Size = zip.Length + 5 }), zip);
        report.Problems.ShouldContain(p => p.Contains("size") && p.Contains((zip.Length + 5).ToString()) && p.Contains(zip.Length.ToString()));
    }

    [Fact]
    public async Task Hash_mismatch_names_file_and_both_hashes()
    {
        var zip = ZipBytes();
        var wrong = new string('c', 64);
        var report = await Run(EntryOf(VersionFor(zip) with { Sha256 = wrong }), zip);
        report.Problems.ShouldContain(p =>
            p.StartsWith("plugins/acme.weather.json") && p.Contains(wrong) && p.Contains(Sha(zip)) && p.Contains("acme.weather-0.3.0.zip"));
    }

    [Fact]
    public async Task Manifest_snapshot_mismatch_names_the_field()
    {
        var zip = ZipBytes();
        var v = VersionFor(zip);
        var report = await Run(EntryOf(v with { Manifest = v.Manifest with { Keyword = "w", Author = "Evil" } }), zip);
        report.Problems.ShouldContain(p => p.Contains("keyword") && p.Contains("author") && !p.Contains("name"));
    }

    [Fact]
    public async Task Zip_id_or_version_differing_from_entry_is_a_problem()
    {
        var zip = ZipBytes(PluginJson.Replace("acme.weather", "acme.other").Replace("0.3.0", "0.4.0"));
        var report = await Run(EntryOf(VersionFor(zip)), zip);
        report.Problems.ShouldContain(p => p.Contains("id") && p.Contains("acme.other"));
        report.Problems.ShouldContain(p => p.Contains("version") && p.Contains("0.4.0"));
    }

    [Fact]
    public async Task Unverified_attestation_is_a_problem()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, new AttestationResult(false, null, null, "no attestation found"));
        report.Problems.ShouldContain(p => p.Contains("no attestation found"));
    }

    [Fact]
    public async Task Attested_commit_differing_from_entry_is_a_problem()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, Good("d"));
        report.Problems.ShouldContain(p => p.Contains("commit") && p.Contains(new string('d', 40)));
    }

    [Fact]
    public async Task Attested_ref_other_than_tag_is_a_problem()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, new AttestationResult(true, new string('b', 40), "refs/heads/main", null));
        report.Problems.ShouldContain(p => p.Contains("refs/heads/main") && p.Contains("refs/tags/v0.3.0"));
    }

    [Fact]
    public async Task Download_failure_is_a_problem_naming_the_url()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, releases: new FakeReleases(zip) { Fail = true });
        report.Problems.ShouldContain(p => p.Contains("acme.weather-0.3.0.zip") && p.Contains("The download failed."));
    }

    [Fact]
    public async Task Entry_problems_skip_the_download()
    {
        var zip = ZipBytes();
        var releases = new FakeReleases(zip);
        var report = await Run(EntryOf(VersionFor(zip) with { Tag = "wrong" }), zip, releases: releases);
        report.Problems.ShouldNotBeEmpty();
        releases.Downloads.ShouldBeEmpty();
    }

    [Fact]
    public async Task Versions_already_on_main_are_not_downloaded()
    {
        var zip = ZipBytes();
        var old = VersionFor(zip, "0.2.0", "a");
        var releases = new FakeReleases(zip);
        var report = await Run(EntryOf(old), zip, releases: releases, onMain: EntryOf(old));
        report.Problems.ShouldBeEmpty();
        releases.Downloads.ShouldBeEmpty();
    }

    [Fact]
    public async Task Changed_repo_is_a_warning_not_a_problem()
    {
        var zip = ZipBytes();
        var old = VersionFor(zip, "0.2.0", "a");
        var v = VersionFor(zip) with { Url = "https://github.com/evil/fork/releases/download/v0.3.0/acme.weather-0.3.0.zip" };
        var entry = EntryOf(old, v) with { Repo = "evil/fork" };
        var releases = new FakeReleases(zip);
        var report = await Run(entry, zip, att: Good(), onMain: EntryOf(old), releases: releases);
        report.Problems.ShouldBeEmpty();
        releases.Downloads.ShouldBe([v.Url]);
        report.Warnings.ShouldContain(w => w.Contains("acme/ignis-weather") && w.Contains("evil/fork"));
        report.SummaryMarkdown.ShouldContain("evil/fork");
    }

    [Fact]
    public async Task Summary_has_permissions_in_words_and_compare_link()
    {
        var zip = ZipBytes();
        var old = VersionFor(zip, "0.2.0", "a");
        var report = await Run(EntryOf(old, VersionFor(zip)), zip, onMain: EntryOf(old));

        report.SummaryMarkdown.ShouldContain("Can use the network.");
        report.SummaryMarkdown.ShouldContain($"https://github.com/acme/ignis-weather/compare/{new string('a', 40)}...{new string('b', 40)}");
        report.SummaryMarkdown.ShouldContain($"https://github.com/acme/ignis-weather/tree/{new string('b', 40)}");
        report.SummaryMarkdown.ShouldContain("acme.weather");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Summary_says_sees_everything_for_global_or_fallback(bool global, bool fallback)
    {
        var zip = ZipBytes(PluginJson.Replace("\"permissions\"", $"\"global\": {global.ToString().ToLowerInvariant()}, \"fallback\": {fallback.ToString().ToLowerInvariant()}, \"permissions\""));
        var v = VersionFor(zip);
        var report = await Run(EntryOf(v with { Manifest = v.Manifest with { Global = global, Fallback = fallback } }), zip);
        report.SummaryMarkdown.ShouldContain("Sees everything you type in Ignis.");
    }

    [Fact]
    public async Task Summary_does_not_say_it_for_a_plain_plugin()
    {
        var zip = ZipBytes();
        (await Run(EntryOf(VersionFor(zip)), zip)).SummaryMarkdown.ShouldNotContain("Sees everything");
    }

    [Fact]
    public async Task Values_from_the_entry_are_escaped_in_the_summary()
    {
        var zip = ZipBytes();
        var v = VersionFor(zip);
        var evil = v with { Manifest = v.Manifest with { Name = "<img src=x>[a](http://evil)", Author = "*bold*" } };
        var report = await Run(EntryOf(evil), zip);
        report.SummaryMarkdown.ShouldNotContain("<img");
        report.SummaryMarkdown.ShouldNotContain("[a](http://evil)");
        report.SummaryMarkdown.ShouldNotContain("*bold*");
    }

    [Fact]
    public async Task Malformed_repo_and_commit_never_become_links()
    {
        var zip = ZipBytes();
        var v = VersionFor(zip) with { Commit = "abc)\n[x](http://e.example)" };
        var report = await Run(EntryOf(v) with { Repo = "evil/x)\n<img src=x>" }, zip);

        report.Problems.ShouldNotBeEmpty();
        report.SummaryMarkdown.ShouldNotContain("https://github.com/evil");
        report.SummaryMarkdown.ShouldContain("- Source: `");
    }

    [Fact]
    public async Task A_repo_ending_in_a_newline_is_not_a_link()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)) with { Repo = "acme/ignis-weather\n" }, zip);
        report.SummaryMarkdown.ShouldNotContain("https://github.com/acme/ignis-weather");
    }

    [Fact]
    public async Task A_commit_ending_in_a_newline_is_not_a_link()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip) with { Commit = new string('b', 40) + "\n" }), zip);
        report.SummaryMarkdown.ShouldNotContain("https://github.com/acme/ignis-weather/tree/");
    }

    [Fact]
    public async Task Autolinks_and_mentions_in_stranger_text_are_defused()
    {
        var zip = ZipBytes();
        var v = VersionFor(zip);
        var evil = v with { Manifest = v.Manifest with { Description = "see http://evil.example and www.evil.example @octocat" } };
        var report = await Run(EntryOf(evil), zip);

        report.SummaryMarkdown.ShouldNotContain("http://evil");
        report.SummaryMarkdown.ShouldNotContain("www.evil");
        report.SummaryMarkdown.ShouldNotContain("@octocat");
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    public async Task Download_that_throws_is_a_problem_and_the_summary_still_comes(Type type)
    {
        var zip = ZipBytes();
        var releases = new FakeReleases(zip) { Throws = (Exception)Activator.CreateInstance(type, "boom")! };
        var report = await Run(EntryOf(VersionFor(zip)), zip, releases: releases);

        report.Problems.ShouldContain(p => p.Contains("acme.weather-0.3.0.zip") && p.Contains("boom"));
        report.SummaryMarkdown.ShouldContain("acme.weather");
    }

    [Fact]
    public async Task Attestation_verifier_that_throws_is_a_problem()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip)), zip, attestationThrows: new InvalidDataException("bad json"));
        report.Problems.ShouldContain(p => p.Contains("bad json") && p.Contains("acme.weather-0.3.0.zip"));
        report.SummaryMarkdown.ShouldContain("Version 0.3.0");
    }

    [Fact]
    public async Task Editing_an_old_version_is_a_problem_even_when_a_new_one_is_added()
    {
        var zip = ZipBytes();
        var old = VersionFor(zip, "0.2.0", "a");
        var releases = new FakeReleases(zip);
        var report = await Run(EntryOf(old with { Sha256 = new string('e', 64) }, VersionFor(zip)), zip, releases: releases, onMain: EntryOf(old));

        report.Problems.ShouldContain(p => p.Contains("0.2.0") && p.Contains("sha256"));
        releases.Downloads.ShouldNotContain(u => u.Contains("v0.2.0"));
    }

    [Fact]
    public async Task Removing_an_old_version_is_a_problem()
    {
        var zip = ZipBytes();
        var old = VersionFor(zip, "0.2.0", "a");
        var report = await Run(EntryOf(VersionFor(zip)), zip, onMain: EntryOf(old));
        report.Problems.ShouldContain(p => p.Contains("0.2.0") && p.Contains("can't be removed"));
    }

    // Withdrawals: every change to "withdrawn" against main is shown to the reviewer; clearing one is a warning.

    private static async Task<CheckReport> Withdrawal(string? onMainVersion, string? nowVersion, string? onMainEntry = null, string? nowEntry = null)
    {
        var zip = ZipBytes();
        var old = VersionFor(zip, "0.2.0", "a");
        var releases = new FakeReleases(zip);
        var report = await Run(
            EntryOf(old with { Withdrawn = nowVersion }) with { Withdrawn = nowEntry }, zip, releases: releases,
            onMain: EntryOf(old with { Withdrawn = onMainVersion }) with { Withdrawn = onMainEntry });
        releases.Downloads.ShouldBeEmpty();
        return report;
    }

    [Fact]
    public async Task Withdrawing_a_version_is_shown_in_the_summary()
    {
        var report = await Withdrawal(null, "Crashes on start.");

        report.Problems.ShouldBeEmpty();
        report.Warnings.ShouldBeEmpty();
        report.SummaryMarkdown.ShouldContain("**Withdrawals:**");
        report.SummaryMarkdown.ShouldContain("- Version 0.2.0 withdrawn: Crashes on start.\n");
    }

    [Fact]
    public async Task Changing_a_version_withdrawal_is_shown_with_the_old_reason()
    {
        var report = await Withdrawal("Old reason.", "New reason.");

        report.Problems.ShouldBeEmpty();
        report.Warnings.ShouldBeEmpty();
        report.SummaryMarkdown.ShouldContain("- Withdrawal of version 0.2.0 changed to: New reason. \\(was: Old reason.\\)\n");
    }

    [Fact]
    public async Task Clearing_a_version_withdrawal_is_shown_and_is_a_warning()
    {
        var report = await Withdrawal("Old reason.", null);

        report.Problems.ShouldBeEmpty();
        report.SummaryMarkdown.ShouldContain("- Withdrawal of version 0.2.0 cleared \\(was: Old reason.\\)\n");
        report.Warnings.ShouldHaveSingleItem().ShouldBe(
            "plugins/acme.weather.json: the withdrawal of version 0.2.0 is cleared (it was: Old reason.); Ignis will offer the version again.");
    }

    [Fact]
    public async Task Withdrawing_changing_and_clearing_the_plugin_are_shown()
    {
        (await Withdrawal(null, null, null, "Abandoned.")).SummaryMarkdown.ShouldContain("- Plugin withdrawn: Abandoned.\n");
        (await Withdrawal(null, null, "Old.", "New.")).SummaryMarkdown.ShouldContain("- Withdrawal of the plugin changed to: New. \\(was: Old.\\)\n");

        var cleared = await Withdrawal(null, null, "Old.", null);
        cleared.SummaryMarkdown.ShouldContain("- Withdrawal of the plugin cleared \\(was: Old.\\)\n");
        cleared.Warnings.ShouldHaveSingleItem().ShouldBe(
            "plugins/acme.weather.json: the withdrawal of the plugin is cleared (it was: Old.); Ignis will offer it again.");
        cleared.Problems.ShouldBeEmpty();
    }

    [Fact]
    public async Task No_withdrawal_change_means_no_withdrawals_section()
    {
        (await Withdrawal("Same.", "Same.", "Same.", "Same.")).SummaryMarkdown.ShouldNotContain("Withdraw");
    }

    [Fact]
    public async Task Reasons_in_the_withdrawals_section_are_escaped()
    {
        var report = await Withdrawal(null, "<img src=x> [a](http://evil) @octocat");

        report.SummaryMarkdown.ShouldNotContain("<img");
        report.SummaryMarkdown.ShouldNotContain("[a](http://evil)");
        report.SummaryMarkdown.ShouldNotContain("@octocat");
    }

    [Fact]
    public async Task A_new_entry_added_withdrawn_shows_it()
    {
        var zip = ZipBytes();
        var report = await Run(EntryOf(VersionFor(zip) with { Withdrawn = "Never mind." }), zip);

        report.SummaryMarkdown.ShouldContain("- Version 0.3.0 withdrawn: Never mind.\n");
    }
}
