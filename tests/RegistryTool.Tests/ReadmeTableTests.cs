using Shouldly;

namespace Ignis.PluginRegistry;

public class ReadmeTableTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "readme-table-" + Guid.NewGuid().ToString("N"));

    public ReadmeTableTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    private static ManifestSnapshot Manifest(string name = "Weather", string? description = "Shows the weather.", string? author = "Acme",
        string[]? permissions = null, bool global = false, bool fallback = false) =>
        new(name, description, author, null, 1, null, permissions ?? ["network"], global, fallback, false, []);

    private static EntryVersion Version(string version, string? withdrawn = null, ManifestSnapshot? manifest = null) => new(
        version, "v" + version, new string('a', 40), "https://github.com/acme/w/releases/download/v" + version + "/w.zip",
        new string('1', 64), 10, "2026-11-01", withdrawn, manifest ?? Manifest());

    private static RegistryEntry Entry(string id, string repo = "acme/weather", string? withdrawn = null, params EntryVersion[] versions) =>
        new(id, repo, "MIT", withdrawn, versions);

    [Fact]
    public void Renders_newest_listed_version()
    {
        var entry = Entry("acme.weather", versions: [
            Version("0.10.0", withdrawn: "broken"),
            Version("0.9.0", manifest: Manifest(description: "New text.")),
            Version("0.2.0", manifest: Manifest(description: "Old text."))]);

        var table = ReadmeTable.Render([entry]);

        table.ShouldBe(
            "| Plugin | Version | Author | What it does | Permissions |\n" +
            "| --- | --- | --- | --- | --- |\n" +
            "| [Weather](https://github.com/acme/weather) | 0.9.0 | Acme | New text. | network |\n");
    }

    [Fact]
    public void Newest_is_by_version_number_not_by_position()
    {
        var entry = Entry("acme.weather", versions: [Version("0.9.0"), Version("0.10.0")]);

        ReadmeTable.Render([entry]).ShouldContain("| 0.10.0 |");
    }

    [Fact]
    public void Leaves_out_withdrawn_plugins()
    {
        var entries = new[]
        {
            Entry("a.gone", "acme/gone", withdrawn: "malware", versions: [Version("1.0.0", manifest: Manifest(name: "Gone"))]),
            Entry("b.allgone", "acme/allgone", versions: [Version("1.0.0", withdrawn: "bad", manifest: Manifest(name: "AllGone"))]),
            Entry("c.none", "acme/none"),
            Entry("d.kept", "acme/kept", versions: [Version("1.0.0", manifest: Manifest(name: "Kept"))]),
        };

        var table = ReadmeTable.Render(entries);

        table.ShouldContain("Kept");
        table.ShouldNotContain("Gone");
        table.ShouldNotContain("AllGone");
        table.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(3);
    }

    [Fact]
    public void Sorts_by_id_and_shows_permissions_and_typing()
    {
        var entries = new[]
        {
            Entry("z.last", "acme/z", versions: [Version("1.0.0", manifest: Manifest(name: "Z", permissions: [], global: true))]),
            Entry("a.first", "acme/a", versions: [Version("1.0.0", manifest: Manifest(name: "A", permissions: ["clipboard", "paste"], fallback: true))]),
            Entry("m.mid", "acme/m", versions: [Version("1.0.0", manifest: Manifest(name: "M", permissions: []))]),
        };

        var rows = ReadmeTable.Render(entries).Split('\n').Skip(2).Where(r => r.Length > 0).ToList();

        rows[0].ShouldEndWith("| clipboard, paste, sees all typing |");
        rows[1].ShouldEndWith("| none |");
        rows[2].ShouldEndWith("| none, sees all typing |");
    }

    [Fact]
    public void Strangers_text_cannot_break_the_table_or_link_out()
    {
        var evil = Manifest(name: "A|B\nC", description: "x | y <b>z</b> @bob https://evil.example", author: "[me](http://x)");
        var table = ReadmeTable.Render([Entry("acme.evil", versions: [Version("1.0.0", manifest: evil)])]);

        var row = table.Split('\n')[2];
        row.Replace("\\|", "").Count(c => c == '|').ShouldBe(6);
        row.ShouldNotContain("<b>");
        row.ShouldNotContain("https://evil");
        row.ShouldNotContain("@bob");
        row.ShouldNotContain("\r");
    }

    [Fact]
    public void An_unclean_repo_is_plain_text_not_a_link()
    {
        var table = ReadmeTable.Render([Entry("acme.odd", "acme/we|ird)", versions: [Version("1.0.0")])]);

        table.ShouldNotContain("](");
        table.Split('\n')[2].Replace("\\|", "").Count(c => c == '|').ShouldBe(6);
    }

    [Fact]
    public void Empty_list_is_the_header_only()
    {
        ReadmeTable.Render([]).ShouldBe("| Plugin | Version | Author | What it does | Permissions |\n| --- | --- | --- | --- | --- |\n");
    }

    private const string Readme = "# Title\n\nbefore\n<!-- plugins:start -->\nold\n<!-- plugins:end -->\nafter\n";

    [Fact]
    public void Apply_replaces_only_between_markers()
    {
        var result = ReadmeTable.Apply(Readme, "| t |\n");

        result.ShouldBe("# Title\n\nbefore\n<!-- plugins:start -->\n| t |\n<!-- plugins:end -->\nafter\n");
        ReadmeTable.Apply(result, "| t |\n").ShouldBe(result);
    }

    [Theory]
    [InlineData("no markers")]
    [InlineData("<!-- plugins:start -->\nonly start")]
    [InlineData("<!-- plugins:end -->\n<!-- plugins:start -->")]
    [InlineData("<!-- plugins:start -->\n<!-- plugins:start -->\n<!-- plugins:end -->")]
    [InlineData("<!-- plugins:start -->\n<!-- plugins:end -->\n<!-- plugins:end -->")]
    public void Apply_refuses_missing_or_misordered_markers(string readme)
    {
        var ex = Should.Throw<InvalidOperationException>(() => ReadmeTable.Apply(readme, "t"));
        ex.Message.ShouldContain("plugins:start");
    }

    private void PutEntry(RegistryEntry entry)
    {
        Directory.CreateDirectory(Path.Combine(dir, "plugins"));
        File.WriteAllText(Path.Combine(dir, "plugins", entry.Id + ".json"), EntryJson.Write(entry));
    }

    [Fact]
    public void Readme_command_rewrites_and_check_detects_drift()
    {
        PutEntry(Entry("acme.weather", versions: [Version("1.0.0")]));
        var readme = Path.Combine(dir, "README.md");
        File.WriteAllText(readme, Readme);
        var plugins = Path.Combine(dir, "plugins");

        var err = new StringWriter();
        ReadmeCommand.Run(plugins, readme, check: true, new StringWriter(), err).ShouldBe(1);
        err.ToString().ShouldContain("README.md is out of date; run: dotnet run --project tools/RegistryTool -- readme");

        ReadmeCommand.Run(plugins, readme, check: false, new StringWriter(), new StringWriter()).ShouldBe(0);
        File.ReadAllText(readme).ShouldContain("| [Weather](https://github.com/acme/weather) | 1.0.0 |");
        ReadmeCommand.Run(plugins, readme, check: true, new StringWriter(), new StringWriter()).ShouldBe(0);
    }

    [Fact]
    public void Readme_command_reports_bad_markers_as_failure()
    {
        var readme = Path.Combine(dir, "README.md");
        File.WriteAllText(readme, "nothing");
        var err = new StringWriter();
        ReadmeCommand.Run(Path.Combine(dir, "plugins"), readme, check: false, new StringWriter(), err).ShouldBe(1);
        err.ToString().ShouldContain("plugins:start");
    }

    [Fact]
    public void Writing_an_entry_also_rewrites_the_readme_table()
    {
        var readme = Path.Combine(dir, "README.md");
        File.WriteAllText(readme, Readme);
        var plugins = Path.Combine(dir, "plugins");

        EntryWriter.Write(plugins, readme, Entry("acme.weather", versions: [Version("1.0.0")]));

        File.Exists(Path.Combine(plugins, "acme.weather.json")).ShouldBeTrue();
        File.ReadAllText(readme).ShouldContain("| [Weather](https://github.com/acme/weather) | 1.0.0 |");
    }

    [Fact]
    public void Writing_an_entry_writes_nothing_when_the_readme_has_no_markers()
    {
        var readme = Path.Combine(dir, "README.md");
        File.WriteAllText(readme, "no markers");
        var plugins = Path.Combine(dir, "plugins");

        Should.Throw<InvalidOperationException>(() => EntryWriter.Write(plugins, readme, Entry("acme.weather", versions: [Version("1.0.0")])));

        File.Exists(Path.Combine(plugins, "acme.weather.json")).ShouldBeFalse();
        File.ReadAllText(readme).ShouldBe("no markers");
    }

    [Fact]
    public void Writing_an_entry_writes_nothing_when_a_sibling_entry_is_bad()
    {
        var readme = Path.Combine(dir, "README.md");
        File.WriteAllText(readme, Readme);
        var plugins = Path.Combine(dir, "plugins");
        Directory.CreateDirectory(plugins);
        File.WriteAllText(Path.Combine(plugins, "broken.json"), "{ nope");

        Should.Throw<InvalidOperationException>(() => EntryWriter.Write(plugins, readme, Entry("acme.weather", versions: [Version("1.0.0")])));

        File.Exists(Path.Combine(plugins, "acme.weather.json")).ShouldBeFalse();
        File.ReadAllText(readme).ShouldBe(Readme);
    }
}
