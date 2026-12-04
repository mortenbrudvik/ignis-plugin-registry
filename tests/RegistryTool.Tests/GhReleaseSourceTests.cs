using System.Net;
using Shouldly;

namespace Ignis.PluginRegistry;

public class GhReleaseSourceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("relsrc").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static string Fixture() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "release-view-assets.json"));

    [Fact]
    public void Lookup_finds_the_single_zip()
    {
        var lookup = GhReleaseSource.ParseLookup(Fixture(), "cli/cli", "v2.106.1");

        lookup.Problem.ShouldBeNull();
        var asset = lookup.Asset.ShouldNotBeNull();
        asset.Name.ShouldBe("gh_2.106.1_windows_386.zip");
        asset.Url.ShouldBe("https://github.com/cli/cli/releases/download/v2.106.1/gh_2.106.1_windows_386.zip");
        asset.Size.ShouldBe(14704127);
    }

    [Fact]
    public void Lookup_zip_extension_is_case_insensitive() =>
        GhReleaseSource.ParseLookup("{\"assets\":[{\"name\":\"P.ZIP\",\"url\":\"u\",\"size\":5}]}", "o/r", "v1")
            .Asset.ShouldNotBeNull().Name.ShouldBe("P.ZIP");

    [Fact]
    public void Lookup_no_zip_is_a_problem()
    {
        var lookup = GhReleaseSource.ParseLookup("{\"assets\":[{\"name\":\"a.txt\",\"url\":\"u\",\"size\":1}]}", "o/r", "v1");

        lookup.Asset.ShouldBeNull();
        lookup.Problem.ShouldBe("Release v1 of o/r has no .zip asset.");
    }

    [Fact]
    public void Lookup_several_zips_is_a_problem()
    {
        var lookup = GhReleaseSource.ParseLookup(
            "{\"assets\":[{\"name\":\"a.zip\",\"url\":\"u\",\"size\":1},{\"name\":\"b.zip\",\"url\":\"v\",\"size\":2}]}", "o/r", "v1");

        lookup.Asset.ShouldBeNull();
        lookup.Problem.ShouldBe("Release v1 of o/r has 2 .zip assets; attach exactly one.");
    }

    [Theory]
    [InlineData("{\"assets\":[{\"name\":\"a.zip\",\"url\":\"u\"}]}")]
    [InlineData("{\"assets\":[{\"name\":\"a.zip\",\"size\":3}]}")]
    [InlineData("{}")]
    [InlineData("garbage")]
    [InlineData("[]")]
    public void Lookup_unreadable_output_is_a_problem(string json)
    {
        var lookup = GhReleaseSource.ParseLookup(json, "o/r", "v1");

        lookup.Asset.ShouldBeNull();
        lookup.Problem.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("-x", "v1")]
    [InlineData("o/r", "--json")]
    public async Task FindZip_refuses_option_like_arguments(string repo, string tag)
    {
        var lookup = await new GhReleaseSource().FindZipAsync(repo, tag, TestContext.Current.CancellationToken);

        lookup.Asset.ShouldBeNull();
        lookup.Problem.ShouldNotBeNull();
    }

    private sealed class FakeHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond());
    }

    private GhReleaseSource Source(Func<HttpResponseMessage> respond) => new(new HttpClient(new FakeHandler(respond)));

    private string Target => Path.Combine(_dir, "p.zip");

    [Fact]
    public async Task Download_writes_the_body()
    {
        var source = Source(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });

        await source.DownloadAsync("http://x/p.zip", Target, 10, TestContext.Current.CancellationToken);

        File.ReadAllBytes(Target).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public async Task Download_content_length_over_cap_is_refused_and_leaves_no_file()
    {
        var source = Source(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[20]) });

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => source.DownloadAsync("http://x/p.zip", Target, 10, TestContext.Current.CancellationToken));

        ex.Message.ShouldBe("The download was larger than 10 bytes.");
        File.Exists(Target).ShouldBeFalse();
    }

    private sealed class NoLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    [Fact]
    public async Task Download_body_over_cap_without_length_is_stopped_and_file_deleted()
    {
        var source = Source(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new NoLengthContent(new byte[50]) });

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => source.DownloadAsync("http://x/p.zip", Target, 10, TestContext.Current.CancellationToken));

        ex.Message.ShouldBe("The download was larger than 10 bytes.");
        File.Exists(Target).ShouldBeFalse();
    }

    [Fact]
    public async Task Download_non_success_status_throws_and_leaves_no_file()
    {
        var source = Source(() => new HttpResponseMessage(HttpStatusCode.NotFound));

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => source.DownloadAsync("http://x/p.zip", Target, 10, TestContext.Current.CancellationToken));

        ex.Message.ShouldContain("404");
        File.Exists(Target).ShouldBeFalse();
    }

    private sealed class FailingContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new IOException("connection reset");
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    [Fact]
    public async Task Download_broken_body_throws_and_deletes_partial_file()
    {
        var source = Source(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new FailingContent() });

        await Should.ThrowAsync<InvalidOperationException>(() => source.DownloadAsync("http://x/p.zip", Target, 10, TestContext.Current.CancellationToken));

        File.Exists(Target).ShouldBeFalse();
    }
}
