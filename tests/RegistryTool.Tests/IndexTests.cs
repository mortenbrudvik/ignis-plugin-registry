using System.Text;
using System.Text.Json;
using Shouldly;

namespace Ignis.PluginRegistry;

public class IndexTests
{
    private static readonly DateTimeOffset Generated = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    private static RegistryEntry Entry(string id)
    {
        var version = EntryRulesTests.Version();
        return EntryRulesTests.Entry(version with { Url = $"https://github.com/acme/{id}/releases/download/v0.3.0/{id}-0.3.0.zip" })
            with { Id = id, Repo = "acme/" + id };
    }

    private static byte[] Index(params string[] ids) =>
        IndexBuilder.Build(ids.Select(Entry).ToList(), 42, Generated);

    private static (byte[] Index, byte[] Sig, string PublicPem) Signed()
    {
        var (priv, pub) = IndexSigner.GenerateKey();
        var index = Index("b.plugin", "a.plugin");
        return (index, IndexSigner.Sign(index, priv, "k1"), pub);
    }

    private static IReadOnlyDictionary<string, string> Keys(string pub, string id = "k1") =>
        new Dictionary<string, string> { [id] = pub };

    [Fact]
    public void Index_sorts_plugins_by_id_and_sets_expiry_30_days()
    {
        var bytes = IndexBuilder.Build([Entry("b.plugin"), Entry("B.plugin"), Entry("a.plugin")], 42,
            new DateTimeOffset(2026, 12, 10, 10, 0, 0, 999, TimeSpan.FromHours(2)));
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        root.GetProperty("format").GetInt32().ShouldBe(1);
        root.GetProperty("sequence").GetInt64().ShouldBe(42);
        root.GetProperty("generated").GetString().ShouldBe("2026-12-10T08:00:00Z");
        root.GetProperty("expires").GetString().ShouldBe("2027-01-09T08:00:00Z");
        root.GetProperty("plugins").EnumerateArray().Select(p => p.GetProperty("id").GetString())
            .ShouldBe(["B.plugin", "a.plugin", "b.plugin"]);
    }

    [Fact]
    public void Index_bytes_are_stable_for_same_input()
    {
        var first = Index("b.plugin", "a.plugin");
        var second = IndexBuilder.Build([Entry("a.plugin"), Entry("b.plugin")], 42, Generated);
        second.ShouldBe(first);

        first.Take(3).ShouldNotBe([0xEF, 0xBB, 0xBF]);
        var text = Encoding.UTF8.GetString(first);
        text.ShouldNotContain("\r");
        text.ShouldEndWith("}\n");
        text.ShouldNotEndWith("\n\n");
        text.ShouldStartWith("{\n  \"format\": 1,\n  \"sequence\": 42,\n  \"generated\": \"2026-12-10T08:00:00Z\",\n  \"expires\": \"2027-01-09T08:00:00Z\",\n  \"plugins\": [\n    {\n      \"id\": \"a.plugin\",");
    }

    [Fact]
    public void A_plugin_in_the_index_has_the_shape_of_its_entry_file()
    {
        var entry = Entry("a.plugin") with { Withdrawn = "Don't use: für" };
        var bytes = IndexBuilder.Build([entry], 1, Generated);
        using var doc = JsonDocument.Parse(bytes);
        var fromIndex = doc.RootElement.GetProperty("plugins")[0].GetRawText();
        using var fromFile = JsonDocument.Parse(EntryJson.Write(entry));
        JsonSerializer.Serialize(JsonDocument.Parse(fromIndex).RootElement)
            .ShouldBe(JsonSerializer.Serialize(fromFile.RootElement));
        Encoding.UTF8.GetString(bytes).ShouldContain("Don't use: für");
    }

    [Fact]
    public void Signed_index_verifies()
    {
        var (index, sig, pub) = Signed();
        IndexSigner.Verify(index, sig, Keys(pub)).ShouldBeTrue();
    }

    [Fact]
    public void One_changed_byte_fails_verification()
    {
        var (index, sig, pub) = Signed();
        index[10] ^= 1;
        IndexSigner.Verify(index, sig, Keys(pub)).ShouldBeFalse();
    }

    [Fact]
    public void Unknown_key_id_fails_verification()
    {
        var (index, sig, pub) = Signed();
        IndexSigner.Verify(index, sig, Keys(pub, "other")).ShouldBeFalse();
    }

    [Fact]
    public void Signature_is_64_bytes_P1363()
    {
        var (_, sig, _) = Signed();
        using var doc = JsonDocument.Parse(sig);
        doc.RootElement.GetProperty("keyId").GetString().ShouldBe("k1");
        Convert.FromBase64String(doc.RootElement.GetProperty("signature").GetString()!).Length.ShouldBe(64);
        var text = Encoding.UTF8.GetString(sig);
        text.ShouldEndWith("}\n");
        text.ShouldNotContain("\r");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"keyId\":\"k1\",\"signature\":\"!!!not base64\"}")]
    [InlineData("{\"keyId\":5,\"signature\":\"AAAA\"}")]
    [InlineData("{\"keyId\":\"../x\",\"signature\":\"AAAA\"}")]
    [InlineData("{\"keyId\":\"..\",\"signature\":\"AAAA\"}")]
    public void Verify_returns_false_for_malformed_signature_files(string file)
    {
        var (index, _, pub) = Signed();
        var keys = new Dictionary<string, string> { ["k1"] = pub, ["../x"] = pub, [".."] = pub };
        IndexSigner.Verify(index, Encoding.UTF8.GetBytes(file), keys).ShouldBeFalse();
    }

    [Fact]
    public void Verify_returns_false_for_a_signature_of_63_bytes()
    {
        var (index, _, pub) = Signed();
        var file = JsonSerializer.Serialize(new { keyId = "k1", signature = Convert.ToBase64String(new byte[63]) });
        IndexSigner.Verify(index, Encoding.UTF8.GetBytes(file), Keys(pub)).ShouldBeFalse();
    }

    [Fact]
    public void Verify_returns_false_for_a_bad_public_key()
    {
        var (index, sig, _) = Signed();
        IndexSigner.Verify(index, sig, Keys("-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----")).ShouldBeFalse();
        IndexSigner.Verify(index, sig, Keys("garbage")).ShouldBeFalse();
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("k1\n")]
    public void Sign_refuses_an_invalid_key_id(string keyId)
    {
        var (priv, _) = IndexSigner.GenerateKey();
        Should.Throw<ArgumentException>(() => IndexSigner.Sign(Index("a.plugin"), priv, keyId));
    }

    [Fact]
    public void Sign_error_never_contains_the_key()
    {
        var ex = Should.Throw<InvalidOperationException>(() => IndexSigner.Sign(Index("a.plugin"), "SECRET-GARBAGE", "k1"));
        ex.Message.ShouldNotContain("SECRET-GARBAGE");
    }

    [Fact]
    public void Generated_keys_are_pkcs8_and_spki_pem()
    {
        var (priv, pub) = IndexSigner.GenerateKey();
        priv.ShouldStartWith("-----BEGIN PRIVATE KEY-----");
        pub.ShouldStartWith("-----BEGIN PUBLIC KEY-----");
    }

    [Fact]
    public async Task Build_index_refuses_an_invalid_entry()
    {
        using var temp = new TempDir();
        var plugins = Directory.CreateDirectory(Path.Combine(temp.Path, "plugins")).FullName;
        File.WriteAllText(Path.Combine(plugins, "good.plugin.json"), EntryJson.Write(Entry("good.plugin")));
        File.WriteAllText(Path.Combine(plugins, "bad.plugin.json"), EntryJson.Write(Entry("other.id")));
        var err = new StringWriter();

        var exit = await IndexCommands.BuildIndexAsync(plugins, Path.Combine(temp.Path, "out"), 1, TimeProvider.System, err, CancellationToken.None);

        exit.ShouldBe(1);
        err.ToString().ShouldContain("bad.plugin.json");
        File.Exists(Path.Combine(temp.Path, "out", "v1", "index.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task Build_index_writes_v1_index_json()
    {
        using var temp = new TempDir();
        var plugins = Directory.CreateDirectory(Path.Combine(temp.Path, "plugins")).FullName;
        File.WriteAllText(Path.Combine(plugins, "a.plugin.json"), EntryJson.Write(Entry("a.plugin")));

        var exit = await IndexCommands.BuildIndexAsync(plugins, Path.Combine(temp.Path, "out"), 7, new FixedTime(Generated), TextWriter.Null, CancellationToken.None);

        exit.ShouldBe(0);
        File.ReadAllBytes(Path.Combine(temp.Path, "out", "v1", "index.json"))
            .ShouldBe(IndexBuilder.Build([Entry("a.plugin")], 7, Generated));
    }

    [Fact]
    public void Keygen_writes_the_public_key_only_and_refuses_to_replace_it()
    {
        using var temp = new TempDir();
        var keys = Path.Combine(temp.Path, "keys");
        var stdout = new StringWriter();

        IndexCommands.Keygen("2026-12", keys, stdout, TextWriter.Null).ShouldBe(0);

        stdout.ToString().ShouldContain("BEGIN PRIVATE KEY");
        var file = File.ReadAllText(Path.Combine(keys, "2026-12.pem"));
        file.ShouldContain("BEGIN PUBLIC KEY");
        file.ShouldNotContain("PRIVATE");
        Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories).Length.ShouldBe(1);
        IndexCommands.Keygen("2026-12", keys, TextWriter.Null, TextWriter.Null).ShouldBe(1);
        IndexCommands.Keygen("../x", keys, TextWriter.Null, TextWriter.Null).ShouldBe(1);
    }

    [Fact]
    public void Sign_command_fails_when_the_key_is_unset_and_verify_command_checks_the_file()
    {
        using var temp = new TempDir();
        var indexPath = Path.Combine(temp.Path, "index.json");
        var (priv, pub) = IndexSigner.GenerateKey();
        File.WriteAllBytes(indexPath, Index("a.plugin"));
        var keys = Directory.CreateDirectory(Path.Combine(temp.Path, "keys")).FullName;
        File.WriteAllText(Path.Combine(keys, "k1.pem"), pub);

        var old = Environment.GetEnvironmentVariable(IndexCommands.SigningKeyVariable);
        try
        {
            Environment.SetEnvironmentVariable(IndexCommands.SigningKeyVariable, null);
            var err = new StringWriter();
            IndexCommands.Sign(indexPath, "k1", err).ShouldBe(1);
            err.ToString().ShouldContain(IndexCommands.SigningKeyVariable);
            IndexCommands.Verify(indexPath, keys, TextWriter.Null).ShouldBe(1);

            Environment.SetEnvironmentVariable(IndexCommands.SigningKeyVariable, priv);
            IndexCommands.Sign(indexPath, "k1", TextWriter.Null).ShouldBe(0);
            IndexCommands.Verify(indexPath, keys, TextWriter.Null).ShouldBe(0);

            File.AppendAllText(indexPath, " ");
            var why = new StringWriter();
            IndexCommands.Verify(indexPath, keys, why).ShouldBe(1);
            why.ToString().ShouldNotBeEmpty();
        }
        finally
        {
            Environment.SetEnvironmentVariable(IndexCommands.SigningKeyVariable, old);
        }
    }

    private static string Contract(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "contract", name);

    [Fact]
    public void Contract_fixture_verifies_with_its_key()
    {
        var index = File.ReadAllBytes(Contract("index.json"));
        var sig = File.ReadAllBytes(Contract("index.json.sig"));
        var keys = new Dictionary<string, string> { ["test-2026-12"] = File.ReadAllText(Contract("test-key.pem")) };

        IndexSigner.Verify(index, sig, keys).ShouldBeTrue();

        using var doc = JsonDocument.Parse(index);
        doc.RootElement.GetProperty("format").GetInt32().ShouldBe(1);
        doc.RootElement.GetProperty("plugins").GetArrayLength().ShouldBe(2);
        doc.RootElement.GetProperty("plugins").EnumerateArray()
            .Select(p => EntryJson.Read(p.GetRawText()))
            .ShouldAllBe(e => EntryRules.Check(e, e.Id + ".json", Array.Empty<string>(), null).Count == 0);
    }

    [Fact]
    public void Fixtures_hold_no_private_key()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures"), "*", SearchOption.AllDirectories);
        files.ShouldContain(f => f.EndsWith("test-key.pem"));
        foreach (var file in files)
            File.ReadAllText(file).ShouldNotContain("PRIVATE KEY", customMessage: file);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("registry-index").FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
}
