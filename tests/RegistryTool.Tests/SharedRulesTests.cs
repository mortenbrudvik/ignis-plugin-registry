using Shouldly;

namespace Ignis.PluginRegistry;

/// <summary>Rules that live in one place and are used in several: these keep the users of each from drifting apart.</summary>
public class SharedRulesTests
{
    [Fact]
    public void Every_known_permission_has_words_in_the_summary_and_no_other_has()
    {
        ReviewSummary.Phrases.Keys.Order(StringComparer.Ordinal)
            .ShouldBe(ManifestRules.KnownPermissions.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("acme/ignis-weather", true)]
    [InlineData("a/b", true)]
    [InlineData("a.b_c-d/e.f_g-h", true)]
    [InlineData("-a/b", false)]
    [InlineData("a/b/c", false)]
    [InlineData("a b/c", false)]
    [InlineData("a/b\n", false)]
    [InlineData("a/b)", false)]
    [InlineData("acme", false)]
    public void A_repo_is_a_link_in_the_summary_exactly_when_the_entry_rules_accept_it(string repo, bool plain)
    {
        ReviewSummary.IsPlainRepo(repo).ShouldBe(plain);
        var accepted = !EntryRules.Check(EntryRulesTests.Entry() with { Repo = repo }, "acme.weather.json", [], null)
            .Any(p => p.Contains("must be written owner/name"));
        accepted.ShouldBe(plain);
    }

    [Theory]
    [InlineData("acme.weather", true)]
    [InlineData("a", true)]
    [InlineData("-a", false)]
    [InlineData(".a", false)]
    [InlineData("a/b", false)]
    [InlineData("a b", false)]
    public void An_id_is_accepted_in_plugin_json_exactly_when_it_is_accepted_in_an_entry(string id, bool valid)
    {
        var entryAccepts = !EntryRules.Check(EntryRulesTests.Entry() with { Id = id }, id + ".json", [], null)
            .Any(p => p.Contains("is not allowed"));
        var manifest = $$"""{ "id": "{{id}}", "name": "X", "version": "1.0.0", "protocolVersion": 1, "run": { "command": "x.exe" } }""";
        var manifestAccepts = !ManifestRules.Check(System.Text.Encoding.UTF8.GetBytes(manifest), "", ["plugin.json", "x.exe"])
            .Problems.Any(p => p.Contains("id"));

        entryAccepts.ShouldBe(valid);
        manifestAccepts.ShouldBe(valid);
    }

    [Fact]
    public void The_id_rule_allows_128_characters_and_not_129_in_both()
    {
        EntryRules.IdPattern().IsMatch(new string('a', 128)).ShouldBeTrue();
        EntryRules.IdPattern().IsMatch(new string('a', 129)).ShouldBeFalse();
    }
}
