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
}
