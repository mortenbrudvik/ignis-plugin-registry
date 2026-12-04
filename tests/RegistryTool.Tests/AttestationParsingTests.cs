using Shouldly;

namespace Ignis.PluginRegistry;

public class AttestationParsingTests
{
    // Real output of `gh attestation verify gh_2.106.1_windows_386.zip --repo cli/cli --format json` (one result kept).
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Parse_reads_commit_and_ref()
    {
        var result = GhAttestationVerifier.Parse(0, Fixture("attestation-verify.json"), "");

        result.Verified.ShouldBeTrue();
        result.Commit.ShouldBe("9171e63e7e6028db976bd064d9f65ce62c93d2ff");
        result.Ref.ShouldBe("refs/heads/trunk");
        result.Problem.ShouldBeNull();
    }

    [Fact]
    public void Parse_reads_the_signer_workflow()
    {
        GhAttestationVerifier.Parse(0, Fixture("attestation-verify.json"), "").SignerWorkflow
            .ShouldBe("https://github.com/cli/cli/.github/workflows/deployment.yml@refs/heads/trunk");
    }

    // A ZIP built on the author's own machine (a self-hosted runner) must not pass: the attestation would only say
    // that the author's machine said so.
    [Fact]
    public void Gh_is_asked_to_refuse_self_hosted_runners()
    {
        GhAttestationVerifier.Arguments("C:/t/plugin.zip", "acme/ignis-weather").ShouldBe(
            ["attestation", "verify", "C:/t/plugin.zip", "--repo", "acme/ignis-weather", "--deny-self-hosted-runners", "--format", "json"]);
    }

    [Fact]
    public void Parse_nonzero_exit_gives_problem_with_stderr()
    {
        var result = GhAttestationVerifier.Parse(1, "", "  verification failed: no attestations found \n");

        result.Verified.ShouldBeFalse();
        result.Commit.ShouldBeNull();
        result.Problem.ShouldNotBeNull().ShouldContain("verification failed: no attestations found");
    }

    [Fact]
    public void Parse_empty_array_is_not_verified()
    {
        var result = GhAttestationVerifier.Parse(0, "[]", "");

        result.Verified.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[{\"verificationResult\":{}}]")]
    [InlineData("[{\"verificationResult\":{\"signature\":{\"certificate\":{\"sourceRepositoryDigest\":\"\"}}}}]")]
    public void Parse_unusable_output_is_not_verified(string stdout)
    {
        var result = GhAttestationVerifier.Parse(0, stdout, "");

        result.Verified.ShouldBeFalse();
        result.Problem.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("--repo")]
    [InlineData("-x")]
    public async Task Verify_refuses_option_like_arguments(string bad)
    {
        var verifier = new GhAttestationVerifier();

        (await verifier.VerifyAsync("a.zip", bad, TestContext.Current.CancellationToken)).Verified.ShouldBeFalse();
        (await verifier.VerifyAsync(bad, "o/r", TestContext.Current.CancellationToken)).Problem.ShouldNotBeNull();
    }

    [Fact]
    public void Parse_skips_results_without_a_digest()
    {
        var json = "[{\"verificationResult\":{}},{\"verificationResult\":{\"signature\":{\"certificate\":{\"sourceRepositoryDigest\":\"abc123\",\"sourceRepositoryRef\":\"refs/tags/v1\"}}}}]";

        var result = GhAttestationVerifier.Parse(0, json, "");

        result.Verified.ShouldBeTrue();
        result.Commit.ShouldBe("abc123");
        result.Ref.ShouldBe("refs/tags/v1");
    }

    private static string Result(string commit, string @ref) =>
        $"{{\"verificationResult\":{{\"signature\":{{\"certificate\":{{\"sourceRepositoryDigest\":\"{commit}\",\"sourceRepositoryRef\":\"{@ref}\"}}}}}}}}";

    [Fact]
    public void Parse_refuses_attestations_that_disagree_on_the_commit()
    {
        var result = GhAttestationVerifier.Parse(0, $"[{Result("abc", "refs/tags/v1")},{Result("def", "refs/tags/v1")}]", "");

        result.Verified.ShouldBeFalse();
        result.Problem.ShouldBe("The attestations disagree on the commit.");
    }

    [Fact]
    public void Parse_refuses_attestations_that_disagree_on_the_ref()
    {
        var result = GhAttestationVerifier.Parse(0, $"[{Result("abc", "refs/tags/v1")},{Result("abc", "refs/heads/main")}]", "");

        result.Verified.ShouldBeFalse();
        result.Problem.ShouldBe("The attestations disagree on the ref.");
    }

    [Fact]
    public void Parse_takes_attestations_that_agree()
    {
        var result = GhAttestationVerifier.Parse(0, $"[{Result("abc", "refs/tags/v1")},{{\"verificationResult\":{{}}}},{Result("abc", "refs/tags/v1")}]", "");

        result.Verified.ShouldBeTrue();
        result.Commit.ShouldBe("abc");
    }
}
