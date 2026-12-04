using System.IO.Compression;
using System.Text;
using Shouldly;

namespace Ignis.PluginRegistry;

public class PackageRulesTests
{
    private const string FullManifest = """
        {
          // comments and trailing commas are fine, as in Ignis
          "Id": "acme.weather",
          "name": "Weather",
          "description": "Shows the weather.",
          "version": "0.3.0",
          "author": "Acme",
          "keyword": "wx",
          "protocolVersion": 1,
          "minIgnisVersion": "1.20.0",
          "run": { "command": "weather.exe" },
          "permissions": ["network", "clipboard"],
          "global": true,
          "fallback": true,
          "items": { "refresh": "PT1H" },
          "settings": [
            { "key": "city", "type": "string", "label": "City" },
            { "key": "token", "type": "secret", "label": "Token" },
            { "key": "other", "type": "string", "label": "Other" },
          ],
        }
        """;

    private static string Manifest(string run = "weather.exe", string extra = "", int protocol = 1) =>
        $$"""{ "id": "acme.weather", "name": "Weather", "version": "0.3.0", "protocolVersion": {{protocol}}, "run": { "command": "{{run.Replace("\\", "\\\\")}}" }{{extra}} }""";

    private static MemoryStream Zip(params (string Name, string Content)[] files) =>
        Zip(files.Select(f => (f.Name, Encoding.UTF8.GetBytes(f.Content))).ToArray());

    private static MemoryStream Zip(params (string Name, byte[] Content)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = e.Open();
                s.Write(content);
            }
        }
        ms.Position = 0;
        return ms;
    }

    private static PackageResult Check(MemoryStream zip, PackageLimits? limits = null) => PackageRules.Check(zip, limits);

    private static PackageResult CheckFiles(string manifest, params string[] others) =>
        Check(Zip([("plugin.json", manifest), .. others.Select(o => (o, "x"))]));

    [Fact]
    public void Valid_package_gives_its_manifest_snapshot()
    {
        var r = CheckFiles(FullManifest, "weather.exe");

        r.Problems.ShouldBeEmpty();
        r.Id.ShouldBe("acme.weather");
        r.Version.ShouldBe("0.3.0");
        r.Manifest.ShouldBe(new ManifestSnapshot("Weather", "Shows the weather.", "Acme", "wx", 1, "1.20.0",
            ["network", "clipboard"], true, true, true, ["string", "secret"]));
    }

    [Fact]
    public void Plain_package_has_no_item_source_and_no_settings()
    {
        var r = CheckFiles(Manifest(), "weather.exe");

        r.Problems.ShouldBeEmpty();
        r.Manifest!.ItemSource.ShouldBeFalse();
        r.Manifest.SettingTypes.ShouldBeEmpty();
        r.Manifest.Permissions.ShouldBeEmpty();
    }

    [Fact]
    public void Manifest_in_single_top_folder_is_found()
    {
        var r = Check(Zip(("weather/plugin.json", Manifest("bin/weather.exe")), ("weather/bin/weather.exe", "x")));

        r.Problems.ShouldBeEmpty();
        r.Id.ShouldBe("acme.weather");
    }

    [Fact]
    public void Manifest_two_folders_deep_is_refused()
    {
        var r = Check(Zip(("a/b/plugin.json", Manifest()), ("a/b/weather.exe", "x")));

        r.Problems.ShouldHaveSingleItem().ShouldContain("plugin.json");
        r.Manifest.ShouldBeNull();
    }

    [Fact]
    public void Two_top_folders_without_root_manifest_is_refused()
    {
        var r = Check(Zip(("a/plugin.json", Manifest()), ("b/weather.exe", "x")));

        r.Problems.ShouldHaveSingleItem().ShouldContain("plugin.json");
    }

    [Fact]
    public void More_than_2000_entries_is_refused()
    {
        var files = Enumerable.Range(0, 2001).Select(i => ($"f{i}.txt", "")).ToList();
        files.Add(("plugin.json", Manifest()));
        files.Add(("weather.exe", "x"));

        var r = Check(Zip(files.ToArray()));

        r.Problems.ShouldContain(p => p.Contains("2,000"));
    }

    [Fact]
    public void Exactly_the_entry_limit_is_fine()
    {
        var r = Check(Zip(("plugin.json", Manifest()), ("weather.exe", "x"), ("a.txt", "x")), new PackageLimits { MaxEntries = 3 });

        r.Problems.ShouldBeEmpty();
    }

    [Fact]
    public void Over_100_MB_unpacked_is_refused()
    {
        var r = Check(Zip(("plugin.json", Manifest()), ("weather.exe", "x"), ("big.bin", new string('a', 600))),
            new PackageLimits { MaxTotalSize = 500 });

        r.Problems.ShouldContain(p => p.Contains("unpacks to more than"));
        PackageLimits.Default.MaxTotalSize.ShouldBe(100L * 1024 * 1024);
    }

    [Fact]
    public void Compression_ratio_over_100_on_large_file_is_refused()
    {
        var zeros = new byte[2 * 1024 * 1024];

        var r = Check(Zip(("plugin.json", Encoding.UTF8.GetBytes(Manifest())), ("weather.exe", Encoding.UTF8.GetBytes("x")), ("big.bin", zeros)));

        r.Problems.ShouldContain(p => p.Contains("big.bin") && p.Contains("100 times"));
    }

    [Fact]
    public void Small_file_with_high_ratio_is_fine()
    {
        var r = Check(Zip(("plugin.json", Encoding.UTF8.GetBytes(Manifest())), ("weather.exe", Encoding.UTF8.GetBytes("x")), ("z.bin", new byte[100_000])));

        r.Problems.ShouldBeEmpty();
    }

    [Fact]
    public void Protocol_version_other_than_1_is_refused()
    {
        CheckFiles(Manifest(protocol: 2), "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("protocolVersion");
        CheckFiles("""{ "id": "a", "name": "A", "run": { "command": "a.exe" } }""", "a.exe")
            .Problems.ShouldContain(p => p.Contains("protocolVersion"));
    }

    [Fact]
    public void Unknown_permission_is_refused() =>
        CheckFiles(Manifest(extra: """, "permissions": ["network", "root"]"""), "weather.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain("root");

    [Fact]
    public void Unknown_setting_type_is_refused() =>
        CheckFiles(Manifest(extra: """, "settings": [{ "key": "k", "type": "color", "label": "K" }]"""), "weather.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain("color");

    [Fact]
    public void Bad_min_ignis_version_is_refused() =>
        CheckFiles(Manifest(extra: """, "minIgnisVersion": "soon" """), "weather.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain("minIgnisVersion");

    [Theory]
    [InlineData("..\\x.exe")]
    [InlineData("../x.exe")]
    [InlineData("C:\\x.exe")]
    [InlineData("\\x.exe")]
    [InlineData("/x.exe")]
    [InlineData("sub\\..\\..\\x.exe")]
    public void Run_command_outside_package_is_refused(string command) =>
        CheckFiles(Manifest(command), "x.exe").Problems.ShouldHaveSingleItem().ShouldContain("run.command");

    [Fact]
    public void Run_command_missing_from_package_is_refused() =>
        CheckFiles(Manifest("nothere.exe"), "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("nothere.exe");

    [Fact]
    public void Run_command_not_exe_is_refused() =>
        CheckFiles(Manifest("run.cmd"), "run.cmd").Problems.ShouldHaveSingleItem().ShouldContain(".exe");

    [Fact]
    public void Run_command_with_a_folder_inside_the_package_is_found() =>
        CheckFiles(Manifest("bin\\weather.exe"), "bin/weather.exe").Problems.ShouldBeEmpty();

    [Fact]
    public void Not_a_zip_is_refused()
    {
        var r = Check(new MemoryStream("this is text"u8.ToArray()));

        r.Problems.ShouldBe(["This file isn't a ZIP."]);
        r.Manifest.ShouldBeNull();
    }

    [Fact]
    public void Manifest_that_is_not_json_is_refused() =>
        CheckFiles("{ nope", "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("plugin.json");

    [Fact]
    public void Items_without_keyword_or_global_is_refused() =>
        CheckFiles(Manifest(extra: """, "items": {}"""), "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("items");

    [Fact]
    public void Entry_that_leaves_the_package_is_refused() =>
        Check(Zip(("plugin.json", Manifest()), ("weather.exe", "x"), ("../evil.txt", "x")))
            .Problems.ShouldContain(p => p.Contains("evil.txt"));

    private static IReadOnlyList<string> Setting(string setting) =>
        CheckFiles(Manifest(extra: ", \"settings\": [" + setting + "]"), "weather.exe").Problems;

    [Theory]
    [InlineData("""{ "key": "k", "type": "secret", "label": "K", "default": "x" }""", "cannot have a default")]
    [InlineData("""{ "key": "k", "type": "button", "label": "K", "default": true }""", "cannot have a default")]
    [InlineData("""{ "key": "k", "type": "string", "label": "K", "default": 5 }""", "wrong kind")]
    [InlineData("""{ "key": "k", "type": "number", "label": "K", "default": "5" }""", "wrong kind")]
    [InlineData("""{ "key": "k", "type": "bool", "label": "K", "default": "yes" }""", "wrong kind")]
    [InlineData("""{ "key": "k", "type": "choice", "label": "K" }""", "choices")]
    [InlineData("""{ "key": "k", "type": "choice", "label": "K", "choices": [] }""", "choices")]
    [InlineData("""{ "key": "k", "type": "choice", "label": "K", "choices": ["a"], "default": "b" }""", "not one of its choices")]
    [InlineData("""{ "key": "k", "type": "number", "label": "K", "min": 5, "max": 1 }""", "min above its max")]
    [InlineData("""{ "key": "k", "type": "number", "label": "K", "min": 1, "max": 5, "default": 9 }""", "outside its min and max")]
    [InlineData("""{ "key": "k", "type": "path", "label": "K", "pathKind": "disk" }""", "pathKind")]
    [InlineData("""{ "key": "k", "type": "string", "label": "K" }, { "key": "K", "type": "string", "label": "L" }""", "two settings")]
    [InlineData("""{ "key": "1k", "type": "string", "label": "K" }""", "key")]
    [InlineData("""{ "key": "k", "type": "string" }""", "no label")]
    [InlineData("""{ "key": "k", "label": "K" }""", "no type")]
    [InlineData("null", "empty entry")]
    public void Setting_rule_is_refused(string setting, string expected) =>
        Setting(setting).ShouldContain(p => p.Contains(expected));

    [Fact]
    public void Good_settings_of_every_kind_are_fine() =>
        Setting("""
            { "key": "a", "type": "string", "label": "A", "default": "x" },
            { "key": "b", "type": "number", "label": "B", "min": 1, "max": 5, "default": 3 },
            { "key": "c", "type": "choice", "label": "C", "choices": ["x", "y"], "default": "y" },
            { "key": "d", "type": "path", "label": "D", "pathKind": "folder" },
            { "key": "e", "type": "bool", "label": "E", "default": false }
            """).ShouldBeEmpty();

    [Fact]
    public void More_than_50_settings_is_refused() =>
        Setting(string.Join(",", Enumerable.Range(0, 51).Select(i => $$"""{ "key": "k{{i}}", "type": "string", "label": "K" }""")))
            .ShouldContain(p => p.Contains("more than 50"));

    [Fact]
    public void Unknown_startup_is_refused() =>
        CheckFiles(Manifest(extra: ", \"startup\": \"later\""), "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("startup");

    [Fact]
    public void Missing_name_is_refused() =>
        CheckFiles("""{ "id": "a", "protocolVersion": 1, "run": { "command": "a.exe" } }""", "a.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain("name is required");

    [Fact]
    public void Bad_id_is_refused() =>
        CheckFiles("""{ "id": "..\\x", "name": "A", "protocolVersion": 1, "run": { "command": "a.exe" } }""", "a.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain("is not allowed");

    [Theory]
    [InlineData("\"PT10S\"", "under one minute")]
    [InlineData("\"hourly\"", "ISO 8601")]
    public void Items_refresh_rule_is_refused(string refresh, string expected) =>
        CheckFiles(Manifest(extra: ", \"keyword\": \"k\", \"items\": { \"refresh\": " + refresh + " }"), "weather.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain(expected);

    [Fact]
    public void Items_of_the_wrong_shape_is_refused() =>
        CheckFiles(Manifest(extra: ", \"items\": \"all\""), "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("plugin.json");

    [Fact]
    public void Batch_file_run_command_is_refused() =>
        CheckFiles(Manifest("run.bat"), "run.bat").Problems.ShouldHaveSingleItem().ShouldContain(".exe");

    [Theory]
    [InlineData(""", "run": { "command": "weather.exe", "args": "x" }""")]
    [InlineData(""", "icon": 5""")]
    [InlineData(""", "logLevel": ["debug"]""")]
    [InlineData(""", "settings": [{ "key": "k", "type": "string", "label": "K", "description": {} }]""")]
    public void Wrong_typed_field_Ignis_declares_is_refused(string extra)
    {
        var manifest = extra.Contains("\"run\"")
            ? """{ "id": "acme.weather", "name": "Weather", "protocolVersion": 1""" + extra + " }"
            : Manifest(extra: extra);

        CheckFiles(manifest, "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("could not be read");
    }

    [Fact]
    public void Root_manifest_in_other_letter_case_wins_over_one_in_a_folder()
    {
        var root = Manifest().Replace("acme.weather", "acme.root");
        var sub = Manifest().Replace("acme.weather", "acme.sub");

        var r = Check(Zip(("Plugin.json", root), ("sub/plugin.json", sub), ("weather.exe", "x"), ("sub/weather.exe", "x")));

        r.Id.ShouldBe("acme.root");
    }

    [Fact]
    public void Entries_differing_only_in_letter_case_are_refused() =>
        Check(Zip(("plugin.json", Manifest()), ("weather.exe", "x"), ("Data/a.txt", "1"), ("data/A.txt", "2")))
            .Problems.ShouldHaveSingleItem().ShouldContain("twice");

    [Fact]
    public void Duplicate_entries_are_refused() =>
        Check(Zip(("plugin.json", Manifest()), ("weather.exe", "x"), ("weather.exe", "y")))
            .Problems.ShouldHaveSingleItem().ShouldContain("twice");

    [Fact]
    public void Overflowing_refresh_is_refused_not_thrown() =>
        CheckFiles(Manifest(extra: ", \"keyword\": \"k\", \"items\": { \"refresh\": \"PT99999999999999H\" }"), "weather.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain("ISO 8601");

    [Fact]
    public void Out_of_range_number_default_is_refused_not_thrown() =>
        Setting("""{ "key": "k", "type": "number", "label": "K", "default": 1e999 }""")
            .ShouldContain(p => p.Contains("default"));

    [Fact]
    public void Corrupted_entry_body_is_refused_not_thrown()
    {
        var zip = Zip(("plugin.json", Manifest() + new string(' ', 200)), ("weather.exe", "x"));
        var bytes = zip.ToArray();
        for (var i = 30 + "plugin.json".Length; i < 30 + "plugin.json".Length + 8; i++)
            bytes[i] = 0xFF;

        var r = Check(new MemoryStream(bytes));

        r.Problems.ShouldNotBeEmpty();
    }

    [Fact]
    public void Manifest_over_1_MB_is_refused()
    {
        var noise = new byte[900_000];
        new Random(1).NextBytes(noise);
        var big = """{ "id": "a", "name": "A", "description": " """ + Convert.ToBase64String(noise) + "\" }";

        CheckFiles(big, "weather.exe").Problems.ShouldHaveSingleItem().ShouldContain("larger than 1 MB");
    }

    [Theory]
    [InlineData("C:/evil.txt")]
    [InlineData("a:b.txt")]
    [InlineData("/evil.txt")]
    [InlineData(@"\evil.txt")]
    public void Entry_names_with_a_drive_or_root_are_refused(string name) =>
        Check(Zip(("plugin.json", Manifest()), ("weather.exe", "x"), (name, "x")))
            .Problems.ShouldContain(p => p.Contains("outside the plugin's folder"));

    [Fact]
    public void Deeply_nested_json_is_refused_not_thrown() =>
        CheckFiles(Manifest(extra: ", \"x\": " + new string('[', 5000) + new string(']', 5000)), "weather.exe")
            .Problems.ShouldHaveSingleItem().ShouldContain("could not be read");

    [Fact]
    public void Manifest_with_utf8_bom_is_accepted()
    {
        var json = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(FullManifest)).ToArray();

        var r = Check(Zip(("plugin.json", json), ("weather.exe", Encoding.UTF8.GetBytes("x"))));

        r.Problems.ShouldBeEmpty();
        r.Manifest!.Name.ShouldBe("Weather");
    }

    private static byte[] ManifestOfSize(int size)
    {
        // Random base64 inside a description keeps the ZIP from compressing it past the ratio rule.
        const string head = """{ "id": "a", "name": "A", "protocolVersion": 1, "run": { "command": "weather.exe" }, "description": " """;
        const string tail = "\" }";
        var pad = new byte[(size - head.Length - tail.Length) * 3 / 4 + 4];
        new Random(2).NextBytes(pad);
        var text = Convert.ToBase64String(pad)[..(size - head.Length - tail.Length)];
        var bytes = Encoding.UTF8.GetBytes(head + text + tail);
        bytes.Length.ShouldBe(size);
        return bytes;
    }

    [Fact]
    public void Manifest_of_exactly_1_MiB_is_not_too_large()
    {
        var r = Check(Zip(("plugin.json", ManifestOfSize(1_048_576)), ("weather.exe", Encoding.UTF8.GetBytes("x"))));

        r.Problems.ShouldNotContain(p => p.Contains("larger than 1 MB"));
        r.Problems.ShouldBeEmpty();
    }

    [Fact]
    public void Manifest_of_1_MiB_and_one_byte_is_too_large() =>
        Check(Zip(("plugin.json", ManifestOfSize(1_048_577)), ("weather.exe", Encoding.UTF8.GetBytes("x"))))
            .Problems.ShouldHaveSingleItem().ShouldContain("larger than 1 MB");
}
