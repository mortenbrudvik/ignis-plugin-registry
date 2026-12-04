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
}
