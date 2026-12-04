using System.Runtime.CompilerServices;
using System.Security.Cryptography;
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

    // Ignis downloads at most 5 MB; the registry stops at 4 MB so there is room to act before the list stops working.
    [Fact]
    public void The_index_limit_is_4_MB() => IndexBuilder.MaxBytes.ShouldBe(4 * 1024 * 1024);

    [Fact]
    public async Task Build_index_refuses_an_index_over_the_limit()
    {
        using var temp = new TempDir();
        var plugins = Directory.CreateDirectory(Path.Combine(temp.Path, "plugins")).FullName;
        File.WriteAllText(Path.Combine(plugins, "a.plugin.json"), EntryJson.Write(Entry("a.plugin")));
        var size = IndexBuilder.Build([Entry("a.plugin")], 7, Generated).Length;
        var err = new StringWriter();

        (await IndexCommands.BuildIndexAsync(plugins, Path.Combine(temp.Path, "out"), 7, new FixedTime(Generated), err, CancellationToken.None, maxBytes: size - 1))
            .ShouldBe(1);
        err.ToString().ShouldContain($"The index would be {size} bytes");
        File.Exists(Path.Combine(temp.Path, "out", "v1", "index.json")).ShouldBeFalse();

        (await IndexCommands.BuildIndexAsync(plugins, Path.Combine(temp.Path, "out"), 7, new FixedTime(Generated), TextWriter.Null, CancellationToken.None, maxBytes: size))
            .ShouldBe(0);
    }

    [Theory]
    [InlineData("crlf")]
    [InlineData("bom")]
    [InlineData("indent")]
    public async Task Build_index_refuses_an_entry_file_not_in_canonical_form(string how)
    {
        using var temp = new TempDir();
        var plugins = Directory.CreateDirectory(Path.Combine(temp.Path, "plugins")).FullName;
        var text = EntryJson.Write(Entry("a.plugin"));
        var bytes = how switch
        {
            "crlf" => Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n")),
            "bom" => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)],
            _ => Encoding.UTF8.GetBytes(text.Replace("\n  ", "\n   ")),
        };
        File.WriteAllBytes(Path.Combine(plugins, "a.plugin.json"), bytes);
        var err = new StringWriter();

        var exit = await IndexCommands.BuildIndexAsync(plugins, Path.Combine(temp.Path, "out"), 1, TimeProvider.System, err, CancellationToken.None);

        exit.ShouldBe(1);
        err.ToString().ShouldContain(EntryJson.FormProblem("a.plugin.json"));
        File.Exists(Path.Combine(temp.Path, "out", "v1", "index.json")).ShouldBeFalse();
    }

    // A merged repo change leaves the older versions at the old repo's url; the index is still built.
    [Fact]
    public async Task Build_index_takes_an_entry_whose_older_versions_name_its_old_repo()
    {
        using var temp = new TempDir();
        var plugins = Directory.CreateDirectory(Path.Combine(temp.Path, "plugins")).FullName;
        var old = Entry("a.plugin").Versions[0];
        var moved = EntryRulesTests.Version("0.4.0") with { Url = "https://github.com/acme/moved/releases/download/v0.4.0/a.plugin-0.4.0.zip" };
        var entry = Entry("a.plugin") with { Repo = "acme/moved", Versions = [moved, old] };
        File.WriteAllText(Path.Combine(plugins, "a.plugin.json"), EntryJson.Write(entry));
        var err = new StringWriter();

        var exit = await IndexCommands.BuildIndexAsync(plugins, Path.Combine(temp.Path, "out"), 7, new FixedTime(Generated), err, CancellationToken.None);

        err.ToString().ShouldBeEmpty();
        exit.ShouldBe(0);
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

    private static string SourceFixtures([CallerFilePath] string testFile = "") =>
        Path.Combine(Path.GetDirectoryName(testFile)!, "Fixtures");

    [Fact]
    public void Fixtures_hold_no_private_key()
    {
        var files = Directory.GetFiles(SourceFixtures(), "*", SearchOption.AllDirectories);
        files.ShouldContain(f => f.EndsWith("test-key.pem"));
        foreach (var file in files)
            File.ReadAllText(file).ShouldNotContain("PRIVATE KEY", customMessage: file);
    }

    private static readonly DateTimeOffset ContractGenerated = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Contract_fixture_is_what_the_builder_produces()
    {
        var bytes = File.ReadAllBytes(Contract("index.json"));
        using var doc = JsonDocument.Parse(bytes);
        var plugins = doc.RootElement.GetProperty("plugins").EnumerateArray().Select(p => EntryJson.Read(p.GetRawText())).ToList();
        var generated = DateTimeOffset.Parse(doc.RootElement.GetProperty("generated").GetString()!, System.Globalization.CultureInfo.InvariantCulture);

        IndexBuilder.Build(plugins, doc.RootElement.GetProperty("sequence").GetInt64(), generated).ShouldBe(bytes);
        Encoding.UTF8.GetString(File.ReadAllBytes(Contract("index.json.sig")))
            .ShouldMatch("""^\{"keyId":"test-2026-12","signature":"[A-Za-z0-9+/]{86}=="\}\n\z""");
        File.ReadAllText(Contract("test-key.pem")).ShouldEndWith("-----END PUBLIC KEY-----\n");
    }

    // Opt-in: IGNIS_REGISTRY_REGENERATE_CONTRACT=1 rewrites the fixture in the source tree with a fresh in-memory key.
    // Ignis's copy of the three files must be replaced at the same time.
    [Fact]
    public void Regenerate_contract_fixture()
    {
        if (Environment.GetEnvironmentVariable("IGNIS_REGISTRY_REGENERATE_CONTRACT") != "1")
            return;

        EntryVersion V(string repo, string id, string ver, string commit, string sha, long size, string added, string? withdrawn, ManifestSnapshot m) =>
            new(ver, "v" + ver, commit, $"https://github.com/{repo}/releases/download/v{ver}/{id}-{ver}.zip", sha, size, added, withdrawn, m);
        var weatherM = new ManifestSnapshot("Weather", "Shows the weather for a city.", "Acme", "wx", 1, "1.20.0", ["network", "clipboard"], false, true, false, ["string", "secret", "choice"]);
        var notesM = new ManifestSnapshot("Quick Notes", "Keeps notes you can search.", "Jane Doe", "note", 1, "1.19.0", ["notifications"], true, false, true, ["bool", "path"]);
        var weather = new RegistryEntry("acme.weather", "acme/ignis-weather", "MIT", null, [
            V("acme/ignis-weather", "acme.weather", "0.3.1", "3f2a9c1d5e7b4a6089c1d2e3f4a5b6c7d8e9f001", "9b74c9897bac770ffc029102a200c5de3b2f1a6d8e4c5b7a90183746f5e2d1c0", 48213, "2026-12-01", null, weatherM),
            V("acme/ignis-weather", "acme.weather", "0.3.0", "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678", "5d41402abc4b2a76b9719d911017c592e7a3b1c9d8f6e4a2b0c8d6f4e2a0b8c6", 47990, "2026-11-20", "Crashes on start with some Windows languages; use 0.3.1.", weatherM)]);
        var notes = new RegistryEntry("jane.quicknotes", "jane-doe/ignis-quick-notes", "Apache-2.0", null, [
            V("jane-doe/ignis-quick-notes", "jane.quicknotes", "1.0.0", "00112233445566778899aabbccddeeff00112233", "c3fcd3d76192e4007dfb496cca67e13b1f2e3d4c5b6a79880918273645f4e3d2", 120456, "2026-12-03", null, notesM)]);
        foreach (var e in new[] { notes, weather })
            EntryRules.Check(e, e.Id + ".json", Array.Empty<string>(), null).ShouldBeEmpty();

        var index = IndexBuilder.Build([notes, weather], 42, ContractGenerated);
        var (priv, pub) = IndexSigner.GenerateKey();
        var sig = IndexSigner.Sign(index, priv, "test-2026-12");
        var dir = Path.Combine(SourceFixtures(), "contract");
        File.WriteAllBytes(Path.Combine(dir, "index.json"), index);
        File.WriteAllBytes(Path.Combine(dir, "index.json.sig"), sig);
        File.WriteAllBytes(Path.Combine(dir, "test-key.pem"), new UTF8Encoding(false).GetBytes(pub));
    }

    private static string PemOf(ECDsa key) => key.ExportSubjectPublicKeyInfoPem();

    [Fact]
    public void Verify_rejects_a_public_key_on_another_curve()
    {
        var (index, sig, _) = Signed();
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        IndexSigner.Verify(index, sig, Keys(PemOf(p384))).ShouldBeFalse();
    }

    [Fact]
    public void Verify_rejects_a_good_signature_by_a_256_bit_key_on_another_curve()
    {
        var index = Index("a.plugin");
        var ran = 0;
        foreach (var name in new[] { "secP256k1", "brainpoolP256r1" })
        {
            ECDsa other;
            try { other = ECDsa.Create(ECCurve.CreateFromFriendlyName(name)); }
            catch (Exception ex) when (ex is PlatformNotSupportedException or CryptographicException or ArgumentException) { continue; }
            using (other)
            {
                // The signature is valid for that key: only the curve check can refuse it.
                var raw = other.SignData(index, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
                raw.Length.ShouldBe(64);
                var file = Encoding.UTF8.GetBytes($"{{\"keyId\":\"k1\",\"signature\":\"{Convert.ToBase64String(raw)}\"}}\n");
                other.VerifyData(index, raw, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation).ShouldBeTrue();
                IndexSigner.Verify(index, file, Keys(PemOf(other))).ShouldBeFalse(name);
                ran++;
            }
        }
        if (ran == 0)
            Assert.Skip("The platform cannot create secP256k1 or brainpoolP256r1 keys.");
    }

    [Fact]
    public void Verify_rejects_an_rsa_public_key()
    {
        var (index, sig, _) = Signed();
        using var rsa = RSA.Create(2048);
        IndexSigner.Verify(index, sig, Keys(rsa.ExportSubjectPublicKeyInfoPem())).ShouldBeFalse();
    }

    [Fact]
    public void Sign_refuses_a_key_on_another_curve()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var ex = Should.Throw<ArgumentException>(() => IndexSigner.Sign(Index("a.plugin"), p384.ExportPkcs8PrivateKeyPem(), "k1"));
        ex.Message.ShouldNotContain("BEGIN");
    }

    [Fact]
    public void Verify_rejects_a_der_encoded_signature()
    {
        var (priv, pub) = IndexSigner.GenerateKey();
        var index = Index("a.plugin");
        using var key = ECDsa.Create();
        key.ImportFromPem(priv);
        var der = key.SignData(index, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var file = $"{{\"keyId\":\"k1\",\"signature\":\"{Convert.ToBase64String(der)}\"}}\n";
        IndexSigner.Verify(index, Encoding.UTF8.GetBytes(file), Keys(pub)).ShouldBeFalse();
    }

    [Fact]
    public void Generated_pem_texts_end_with_a_line_feed()
    {
        var (priv, pub) = IndexSigner.GenerateKey();
        priv.ShouldEndWith("-----END PRIVATE KEY-----\n");
        pub.ShouldEndWith("-----END PUBLIC KEY-----\n");
    }

    [Theory]
    [InlineData(0, "false\n", true)]
    [InlineData(0, "false", true)]
    [InlineData(0, "true\n", false)]
    [InlineData(0, "", false)]
    [InlineData(0, "maybe", false)]
    [InlineData(128, "false\n", false)]
    [InlineData(1, "true", false)]
    public void Shallow_check_passes_only_on_a_clean_false(int exit, string stdout, bool passes)
    {
        var problem = IndexCommands.ShallowProblem(exit, stdout);
        (problem is null).ShouldBe(passes);
        if (stdout.Trim() == "true" && exit == 0)
            problem.ShouldBe("The clone is shallow; the sequence needs the full history (fetch-depth: 0).");
    }

    [Fact]
    public async Task Build_index_refuses_a_missing_plugins_folder_but_takes_an_empty_one()
    {
        using var temp = new TempDir();
        var out1 = Path.Combine(temp.Path, "out1");
        (await IndexCommands.BuildIndexAsync(Path.Combine(temp.Path, "nope"), out1, 1, TimeProvider.System, TextWriter.Null, CancellationToken.None)).ShouldBe(1);
        Directory.Exists(out1).ShouldBeFalse();

        var empty = Directory.CreateDirectory(Path.Combine(temp.Path, "plugins")).FullName;
        (await IndexCommands.BuildIndexAsync(empty, Path.Combine(temp.Path, "out2"), 1, TimeProvider.System, TextWriter.Null, CancellationToken.None)).ShouldBe(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Build_index_refuses_a_sequence_below_one(long sequence)
    {
        using var temp = new TempDir();
        var plugins = Directory.CreateDirectory(Path.Combine(temp.Path, "plugins")).FullName;
        (await IndexCommands.BuildIndexAsync(plugins, Path.Combine(temp.Path, "out"), sequence, TimeProvider.System, TextWriter.Null, CancellationToken.None)).ShouldBe(1);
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
