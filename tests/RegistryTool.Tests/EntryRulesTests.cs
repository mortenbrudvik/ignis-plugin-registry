using Shouldly;

namespace Ignis.PluginRegistry;

public class EntryRulesTests
{
    private static readonly IReadOnlyCollection<string> None = [];

    private static ManifestSnapshot Manifest() =>
        new("Weather", "Shows the weather.", "Acme", "wx", 1, "1.20.0", ["network"], false, false, false, ["string"]);

    internal static EntryVersion Version(string version = "0.3.0") => new(
        version, "v" + version, new string('a', 40),
        $"https://github.com/acme/ignis-weather/releases/download/v{version}/acme.weather-{version}.zip",
        new string('b', 64), 1000, "2026-12-04", null, Manifest());

    internal static RegistryEntry Entry(params EntryVersion[] versions) =>
        new("acme.weather", "acme/ignis-weather", "MIT", null, versions.Length == 0 ? [Version()] : versions);

    private static IReadOnlyList<string> Check(RegistryEntry e, string file = "acme.weather.json",
        IReadOnlyCollection<string>? others = null, RegistryEntry? onMain = null) =>
        EntryRules.Check(e, file, others ?? None, onMain);

    [Fact]
    public void An_unknown_manifest_permission_is_refused()
    {
        var v = Version();
        var bad = v with { Manifest = v.Manifest with { Permissions = ["network", "files"] } };
        Check(Entry(bad)).ShouldContain(p => p.Contains("permission") && p.Contains("files"));
    }

    [Fact]
    public void An_unknown_manifest_setting_type_is_refused()
    {
        var v = Version();
        var bad = v with { Manifest = v.Manifest with { SettingTypes = ["string", "color"] } };
        Check(Entry(bad)).ShouldContain(p => p.Contains("setting type") && p.Contains("color"));
    }

    [Fact]
    public void Every_known_permission_and_setting_type_is_allowed()
    {
        var v = Version();
        var all = v with { Manifest = v.Manifest with { Permissions = ManifestRules.KnownPermissions, SettingTypes = ManifestRules.KnownSettingTypes } };
        Check(Entry(all)).ShouldBeEmpty();
    }

    [Fact]
    public void A_good_entry_has_no_problems() => Check(Entry()).ShouldBeEmpty();

    [Fact]
    public void Id_must_equal_file_name() =>
        Check(Entry(), "other.json").ShouldContain(p => p.Contains("acme.weather") && p.Contains("other"));

    [Theory]
    [InlineData("-a")]
    [InlineData("a/b")]
    public void Id_must_follow_the_id_rule(string id) =>
        Check(Entry() with { Id = id }, id + ".json").ShouldContain(p => p.Contains("id") && p.Contains(id));

    [Fact]
    public void Id_of_129_characters_is_refused()
    {
        var id = new string('a', 129);
        Check(Entry() with { Id = id }, id + ".json").ShouldNotBeEmpty();
        var ok = new string('a', 128);
        Check(Entry() with { Id = ok }, ok + ".json").ShouldBeEmpty();
    }

    [Fact]
    public void Id_differing_only_in_case_from_another_is_refused() =>
        Check(Entry() with { Id = "Acme.Weather" }, "Acme.Weather.json", ["acme.weather"])
            .ShouldContain(p => p.Contains("acme.weather"));

    [Theory]
    [InlineData("acme")]
    [InlineData("acme/")]
    [InlineData("/x")]
    [InlineData("a/b/c")]
    [InlineData("a b/c")]
    public void Repo_must_be_owner_slash_name(string repo) =>
        Check(Entry() with { Repo = repo }).ShouldContain(p => p.Contains("repo") && p.Contains(repo));

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.0.0-beta")]
    [InlineData("v1.0.0")]
    [InlineData("01.0.0")]
    [InlineData("1.02.0")]
    [InlineData("1.0.00")]
    public void Version_must_be_three_numbers(string version) =>
        Check(Entry(Version() with
            {
                Version = version,
                Tag = "v" + version,
                Url = $"https://github.com/acme/ignis-weather/releases/download/v{version}/a.zip",
            }))
            .ShouldBe([$"plugins/acme.weather.json: version \"{version}\" must be three numbers like 1.2.3, without leading zeros."]);

    [Theory]
    [InlineData("0.0.0")]
    [InlineData("10.20.30")]
    [InlineData("1.0.0")]
    public void Versions_without_leading_zeros_are_allowed(string version) =>
        Check(Entry(Version(version))).ShouldBeEmpty();

    [Fact]
    public void Duplicate_versions_are_refused() =>
        Check(Entry(Version(), Version())).ShouldContain(p => p.Contains("0.3.0") && p.Contains("twice"));

    [Fact]
    public void Tag_must_be_v_plus_version() =>
        Check(Entry(Version() with { Tag = "0.3.0" })).ShouldContain(p => p.Contains("tag") && p.Contains("v0.3.0"));

    [Theory]
    [InlineData("https://github.com/other/ignis-weather/releases/download/v0.3.0/a.zip")]
    [InlineData("http://github.com/acme/ignis-weather/releases/download/v0.3.0/a.zip")]
    [InlineData("https://github.com/acme/ignis-weather/releases/download/v0.3.0/a.tar")]
    [InlineData("https://github.com/acme/ignis-weather/releases/download/v0.3.0/")]
    [InlineData("https://github.com/acme/ignis-weather/releases/download/v0.3.0/sub/a.zip")]
    public void Url_must_be_a_release_asset_of_the_repo(string url) =>
        Check(Entry(Version() with { Url = url })).ShouldContain(p => p.Contains("url") && p.Contains(url));

    [Theory]
    [InlineData("ABCD")]
    [InlineData("")]
    public void Sha256_must_be_64_lowercase_hex(string sha) =>
        Check(Entry(Version() with { Sha256 = sha })).ShouldContain(p => p.Contains("sha256"));

    [Fact]
    public void Sha256_in_upper_case_is_refused() =>
        Check(Entry(Version() with { Sha256 = new string('B', 64) })).ShouldContain(p => p.Contains("sha256"));

    [Fact]
    public void A_trailing_newline_does_not_pass_a_pattern()
    {
        Check(Entry(Version() with { Sha256 = new string('b', 64) + "\n" })).ShouldContain(p => p.Contains("sha256"));
        Check(Entry(Version() with { Commit = new string('a', 40) + "\n" })).ShouldContain(p => p.Contains("commit"));
        Check(Entry(Version() with { Version = "0.3.0\n", Tag = "v0.3.0\n" })).ShouldContain(p => p.Contains("three numbers"));
        Check(Entry() with { Id = "acme.weather\n" }, "acme.weather\n.json").ShouldContain(p => p.Contains("is not allowed"));
        Check(Entry() with { Repo = "acme/ignis-weather\n" }).ShouldContain(p => p.Contains("must be written owner/name"));
    }

    [Fact]
    public void Blank_entry_withdrawn_is_refused() =>
        Check(Entry() with { Withdrawn = " " }).ShouldContain(p => p.Contains("withdrawn"));

    [Fact]
    public void Commit_must_be_40_lowercase_hex() =>
        Check(Entry(Version() with { Commit = "abc" })).ShouldContain(p => p.Contains("commit"));

    [Fact]
    public void Added_must_be_a_date() =>
        Check(Entry(Version() with { Added = "yesterday" })).ShouldContain(p => p.Contains("added"));

    [Fact]
    public void License_is_required() =>
        Check(Entry() with { License = " " }).ShouldContain(p => p.Contains("license"));

    [Fact]
    public void Listed_version_may_not_change()
    {
        var onMain = Entry();
        var entry = Entry(Version() with { Sha256 = new string('c', 64) });

        Check(entry, onMain: onMain).ShouldContain(p => p.Contains("0.3.0") && p.Contains("sha256"));
    }

    [Fact]
    public void Listed_version_may_not_be_removed()
    {
        var onMain = Entry(Version(), Version("0.4.0"));

        Check(Entry(), onMain: onMain).ShouldContain(p => p.Contains("0.4.0"));
    }

    [Fact]
    public void Listed_version_may_be_withdrawn()
    {
        var onMain = Entry();
        var entry = Entry(Version() with { Withdrawn = "Broken release." });

        Check(entry, onMain: onMain).ShouldBeEmpty();
    }

    [Fact]
    public void A_new_version_of_a_plugin_withdrawn_on_main_is_refused()
    {
        var onMain = Entry() with { Withdrawn = "Abandoned." };
        var entry = Entry(Version(), Version("0.4.0")) with { Withdrawn = null };

        Check(entry, onMain: onMain).ShouldBe([
            "plugins/acme.weather.json: version 0.4.0 is new, but the plugin is withdrawn on main (Abandoned.); a withdrawn plugin takes no new versions.",
        ]);
    }

    [Fact]
    public void A_new_version_of_a_plugin_the_pull_request_withdraws_is_refused()
    {
        var entry = Entry(Version(), Version("0.4.0")) with { Withdrawn = "Abandoned." };

        Check(entry, onMain: Entry()).ShouldBe([
            "plugins/acme.weather.json: version 0.4.0 is new, but the plugin is withdrawn (Abandoned.); a withdrawn plugin takes no new versions.",
        ]);
        Check(entry with { Versions = [Version()] }, onMain: Entry()).ShouldBeEmpty();
    }

    [Fact]
    public void A_new_plugin_added_withdrawn_is_refused() =>
        Check(Entry() with { Withdrawn = "No." }).ShouldContain(p => p.Contains("version 0.3.0 is new") && p.Contains("withdrawn"));

    [Fact]
    public void New_version_may_be_added()
    {
        var onMain = Entry();

        Check(Entry(Version(), Version("0.4.0")), onMain: onMain).ShouldBeEmpty();
    }

    [Fact]
    public void Changed_repo_is_not_reported_by_the_rules()
    {
        var v = Version() with { Url = "https://github.com/acme/other/releases/download/v0.3.0/acme.weather-0.3.0.zip" };

        Check(Entry(v) with { Repo = "acme/other" }, onMain: Entry())
            .ShouldNotContain(p => p.Contains("repo"));
    }

    private static EntryVersion In(string repo, string version) => Version(version) with
    {
        Url = $"https://github.com/{repo}/releases/download/v{version}/acme.weather-{version}.zip",
    };

    // A listed version keeps the url it was listed with; after a repo change only its shape is checked.
    [Fact]
    public void After_a_repo_change_listed_versions_keep_their_old_url_and_new_ones_need_the_new_repo()
    {
        var onMain = Entry(Version("0.3.0"));
        var entry = Entry(Version("0.3.0"), In("acme/moved", "0.4.0")) with { Repo = "acme/moved" };

        Check(entry, onMain: onMain).ShouldBeEmpty();
    }

    [Fact]
    public void After_a_repo_change_a_new_version_at_the_old_repo_is_refused()
    {
        var onMain = Entry(Version("0.3.0"));
        var entry = Entry(Version("0.3.0"), Version("0.4.0")) with { Repo = "acme/moved" };

        Check(entry, onMain: onMain).ShouldBe([
            "plugins/acme.weather.json: version 0.4.0: url \"https://github.com/acme/ignis-weather/releases/download/v0.4.0/acme.weather-0.4.0.zip\" must be https://github.com/acme/moved/releases/download/v0.4.0/ followed by a file name ending .zip.",
        ]);
    }

    [Theory]
    [InlineData("https://github.com/-bad/x/releases/download/v0.3.0/a.zip")]
    [InlineData("https://github.com/acme/releases/download/v0.3.0/a.zip")]
    [InlineData("https://github.com/acme/x/releases/download/v0.3.1/a.zip")]
    [InlineData("https://github.com/acme/x/releases/download/v0.3.0/a.tar")]
    [InlineData("https://github.com/acme/x/releases/download/v0.3.0/sub/a.zip")]
    [InlineData("http://github.com/acme/x/releases/download/v0.3.0/a.zip")]
    public void A_listed_version_from_another_repo_still_needs_the_shape_of_a_release_asset(string url)
    {
        var listed = Version() with { Url = url };

        EntryRules.CheckListed(Entry(listed), "acme.weather.json", None)
            .ShouldContain(p => p.Contains("url") && p.Contains(url));
    }

    [Fact]
    public void A_merged_entry_whose_older_versions_name_its_old_repo_is_fine()
    {
        var entry = Entry(In("acme/moved", "0.4.0"), Version("0.3.0")) with { Repo = "acme/moved" };

        EntryRules.CheckListed(entry, "acme.weather.json", None).ShouldBeEmpty();
        Check(entry).ShouldContain(p => p.Contains("version 0.3.0: url"));
    }

    [Theory]
    [InlineData("con")]
    [InlineData("NUL")]
    [InlineData("com1")]
    [InlineData("LPT9")]
    [InlineData("con.tools")]
    [InlineData("NUL.x")]
    public void Windows_device_names_are_refused_as_ids(string id) =>
        Check(Entry() with { Id = id }, id + ".json").ShouldContain($"plugins/{id}.json: The id \"{id}\" is a name Windows reserves.");

    [Theory]
    [InlineData("console")]
    [InlineData("acme.con")]
    [InlineData("com10")]
    [InlineData("com0")]
    public void Near_misses_of_device_names_stay_allowed(string id) =>
        Check(Entry() with { Id = id }, id + ".json").ShouldNotContain(p => p.Contains("Windows reserves"));
}
