using Shouldly;

namespace Ignis.PluginRegistry;

public class RepositoryInfoTests
{
    [Fact]
    public void A_spdx_id_is_the_license() =>
        GhRepositoryInfo.ParseLicense("""{"licenseInfo":{"spdxId":"MIT","name":"MIT License"}}""").ShouldBe("MIT");

    [Theory]
    [InlineData("""{"licenseInfo":null}""")]
    [InlineData("""{}""")]
    [InlineData("""{"licenseInfo":{"spdxId":"NOASSERTION"}}""")]
    [InlineData("""{"licenseInfo":{"spdxId":""}}""")]
    public void No_recognised_license_is_null(string json) => GhRepositoryInfo.ParseLicense(json).ShouldBeNull();

    [Fact]
    public void Unreadable_json_is_refused() =>
        Should.Throw<InvalidOperationException>(() => GhRepositoryInfo.ParseLicense("not json"));
}
