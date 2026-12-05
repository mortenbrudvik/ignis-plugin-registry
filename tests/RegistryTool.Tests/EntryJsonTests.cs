using Shouldly;

namespace Ignis.PluginRegistry;

public class EntryJsonTests
{
    internal const string Sample = """
        {
          "id": "acme.weather",
          "repo": "acme/ignis-weather",
          "license": "MIT",
          "withdrawn": null,
          "versions": [
            {
              "version": "0.3.0",
              "tag": "v0.3.0",
              "commit": "3f2a9c1d7b8e4a56f0c1d2e3b4a59687c0d1e2f3",
              "url": "https://github.com/acme/ignis-weather/releases/download/v0.3.0/acme.weather-0.3.0.zip",
              "sha256": "9b74c9897bac770ffc029102a200c5de1f1e3b6a8d0e5c4b7a6f5e4d3c2b1a09",
              "size": 48213,
              "added": "2026-12-04",
              "withdrawn": null,
              "manifest": {
                "name": "Weather",
                "description": "Shows the weather.",
                "author": "Acme",
                "keyword": "wx",
                "protocolVersion": 1,
                "minIgnisVersion": "1.20.0",
                "permissions": [
                  "network"
                ],
                "global": false,
                "fallback": false,
                "itemSource": false,
                "settingTypes": [
                  "string",
                  "secret"
                ]
              }
            }
          ]
        }

        """;

    [Fact]
    public void Round_trip_is_byte_identical()
    {
        var text = Sample.Replace("\r\n", "\n");

        var entry = EntryJson.Read(text);

        EntryJson.Write(entry).ShouldBe(text);
    }

    [Fact]
    public void Read_gives_the_values()
    {
        var entry = EntryJson.Read(Sample);

        entry.Id.ShouldBe("acme.weather");
        entry.Versions.Single().Size.ShouldBe(48213);
        entry.Versions.Single().Manifest.Permissions.ShouldBe(["network"]);
    }

    [Fact]
    public void Manifests_compare_by_value()
    {
        var a = EntryJson.Read(Sample).Versions[0].Manifest;
        var b = EntryJson.Read(Sample).Versions[0].Manifest;

        a.ShouldBe(b);
        (a with { SettingTypes = ["string"] }).ShouldNotBe(a);
    }

    [Fact]
    public void Read_refuses_text_that_is_not_an_entry()
    {
        Should.Throw<InvalidDataException>(() => EntryJson.Read("{ nope"));
        Should.Throw<InvalidDataException>(() => EntryJson.Read("null"));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("versions")]
    [InlineData("sha256")]
    [InlineData("manifest")]
    public void Read_names_a_missing_required_field(string field)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(Sample)!.AsObject();
        if (field is "id" or "versions") node.Remove(field);
        else node["versions"]![0]!.AsObject().Remove(field);

        var ex = Should.Throw<InvalidDataException>(() => EntryJson.Read(node.ToJsonString()));
        ex.Message.ShouldContain($"'{field}'", Case.Insensitive);
    }

    [Fact]
    public void Read_refuses_a_null_required_field()
    {
        var text = Sample.Replace("\"id\": \"acme.weather\"", "\"id\": null");

        Should.Throw<InvalidDataException>(() => EntryJson.Read(text)).Message.ShouldContain("'id'");
    }

    [Fact]
    public void Round_trip_keeps_plain_characters_as_written()
    {
        var text = Sample.Replace("Shows the weather.", "Don't show <b>R&D</b> + f\u00fcr \u5929\u6c17").Replace("\r\n", "\n");

        EntryJson.Write(EntryJson.Read(text)).ShouldBe(text);
    }

    private static string Lf => Sample.Replace("\r\n", "\n");

    // A misspelt field would otherwise be dropped without a word: "witdrawn" would leave the version offered.
    [Theory]
    [InlineData("  \"withdrawn\": null,\n  \"versions\"", "  \"withdrawn\": null,\n  \"witdrawn\": \"Malware.\",\n  \"versions\"")]
    [InlineData("      \"withdrawn\": null,\n", "      \"withdrawn\": null,\n      \"witdrawn\": \"Broken.\",\n")]
    [InlineData("        \"global\": false,\n", "        \"global\": false,\n        \"extra\": 1,\n")]
    public void Read_refuses_an_unknown_property(string find, string replace)
    {
        Lf.ShouldContain(find);
        var ex = Should.Throw<InvalidDataException>(() => EntryJson.Read(Lf.Replace(find, replace)));
        ex.Message.ShouldContain("could not be mapped");
    }

    // With a duplicate key, which value counts would depend on the reader; Ignis and the reviewer could read different ones.
    [Fact]
    public void Read_refuses_a_duplicate_property()
    {
        var text = Lf.Replace("  \"withdrawn\": null,\n  \"versions\"", "  \"withdrawn\": \"Malware.\",\n  \"withdrawn\": null,\n  \"versions\"");
        text.ShouldNotBe(Lf);

        Should.Throw<InvalidDataException>(() => EntryJson.Read(text)).Message.ShouldContain("withdrawn");
    }

    [Fact]
    public void Read_refuses_a_property_name_in_another_letter_case()
    {
        Should.Throw<InvalidDataException>(() => EntryJson.Read(Lf.Replace("\"license\":", "\"License\":")));
    }

    [Fact]
    public void Canonical_text_is_what_write_gives()
    {
        EntryJson.IsCanonical(Lf).ShouldBeTrue();
        EntryJson.IsCanonical(Lf.Replace("\n", "\r\n")).ShouldBeFalse();
        EntryJson.IsCanonical(Lf.TrimEnd('\n')).ShouldBeFalse();
        EntryJson.IsCanonical(Lf + "\n").ShouldBeFalse();
        EntryJson.IsCanonical(Lf.Replace("\n  ", "\n    ")).ShouldBeFalse();
        EntryJson.IsCanonical(Lf.Replace("\"repo\": \"acme/ignis-weather\",\n  \"license\": \"MIT\",", "\"license\": \"MIT\",\n  \"repo\": \"acme/ignis-weather\",")).ShouldBeFalse();
        EntryJson.IsCanonical(Lf.Replace("Shows the weather.", "Shows the \\u0077eather.")).ShouldBeFalse();
    }

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];
    private static byte[] Utf8(string s) => new System.Text.UTF8Encoding(false).GetBytes(s);

    [Fact]
    public void Canonical_bytes_are_utf8_without_a_bom_exactly_as_write_gives()
    {
        EntryJson.IsCanonical(Utf8(Lf)).ShouldBeTrue();
        EntryJson.CanonicalBytes(EntryJson.Read(Lf)).ShouldBe(Utf8(Lf));
        EntryJson.IsCanonical([.. Bom, .. Utf8(Lf)]).ShouldBeFalse();
        EntryJson.IsCanonical(Utf8(Lf.Replace("\n", "\r\n"))).ShouldBeFalse();
    }

    [Fact]
    public void Bytes_that_are_not_utf8_are_not_canonical()
    {
        // "Shows the weather." with one byte replaced by 0xFF; a lenient decoder would turn it into U+FFFD.
        var bytes = Utf8(Lf);
        var at = Lf.IndexOf("weather.", StringComparison.Ordinal);
        bytes[at] = 0xFF;
        EntryJson.IsCanonical(bytes).ShouldBeFalse();
    }

    [Fact]
    public void Decode_strips_a_bom_and_refuses_bytes_that_are_not_utf8()
    {
        EntryJson.Decode([.. Bom, .. Utf8(Lf)]).ShouldBe(Lf);
        EntryJson.Decode(Utf8(Lf)).ShouldBe(Lf);
        var bytes = Utf8(Lf);
        bytes[10] = 0xC0;
        Should.Throw<InvalidDataException>(() => EntryJson.Decode(bytes)).Message.ShouldContain("not valid UTF-8");
    }

    [Fact]
    public void Text_that_cannot_be_read_is_not_canonical() =>
        EntryJson.IsCanonical("{ nope").ShouldBeFalse();

    [Fact]
    public void The_form_problem_names_the_file_and_the_format_command() =>
        EntryJson.FormProblem("acme.weather.json").ShouldBe(
            "plugins/acme.weather.json is not in the form RegistryTool writes; run: dotnet run --project tools/RegistryTool -- format plugins/acme.weather.json");
}
