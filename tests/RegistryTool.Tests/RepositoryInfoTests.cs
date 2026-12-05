using Shouldly;

namespace Ignis.PluginRegistry;

public class RepositoryInfoTests
{
    // The shape of `gh api repos/<owner>/<name>` (trimmed): the license is "license", its id "spdx_id". `gh repo view
    // --json licenseInfo` gives no SPDX id at all, which is why the REST endpoint is asked.
    [Fact]
    public void A_spdx_id_is_the_license() =>
        GhRepositoryInfo.ParseLicense("""{"full_name":"mortenbrudvik/ignis-plugin-example","license":{"key":"mit","name":"MIT License","spdx_id":"MIT","url":"https://api.github.com/licenses/mit","node_id":"MDc6TGljZW5zZTEz"}}""").ShouldBe("MIT");

    [Theory]
    [InlineData("""{"license":null}""")]
    [InlineData("""{}""")]
    [InlineData("""{"license":{"key":"other","name":"Other","spdx_id":"NOASSERTION","url":null}}""")]
    [InlineData("""{"license":{"spdx_id":""}}""")]
    [InlineData("""{"license":{"spdx_id":null}}""")]
    [InlineData("""{"licenseInfo":{"key":"mit","name":"MIT License","nickname":""}}""")]
    public void No_recognised_license_is_null(string json) => GhRepositoryInfo.ParseLicense(json).ShouldBeNull();

    [Fact]
    public void The_license_is_asked_of_the_repository_endpoint() =>
        GhRepositoryInfo.LicenseArguments("acme/ignis-weather").ShouldBe(["api", "repos/acme/ignis-weather"]);

    [Theory]
    [InlineData("acme")]
    [InlineData("acme/")]
    [InlineData("/weather")]
    [InlineData("acme/weather/releases")]
    [InlineData("acme/..")]
    [InlineData("../weather")]
    [InlineData("acme/.")]
    [InlineData("acme/weather?x=1")]
    [InlineData("-acme/weather")]
    [InlineData("acme/we ather")]
    public void A_repository_that_is_not_owner_slash_name_is_not_asked(string repo) =>
        Should.Throw<InvalidOperationException>(() => GhRepositoryInfo.LicenseArguments(repo));

    [Fact]
    public void Unreadable_json_is_refused() =>
        Should.Throw<InvalidOperationException>(() => GhRepositoryInfo.ParseLicense("not json"));
}
