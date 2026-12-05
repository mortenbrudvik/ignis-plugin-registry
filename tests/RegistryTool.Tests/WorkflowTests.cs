using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Shouldly;

namespace Ignis.PluginRegistry;

/// <summary>The workflows are the registry's security boundary; these keep their shape from drifting.</summary>
public class WorkflowTests
{
    private static string Workflow(string name, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".github", "workflows", name));

    private static int Count(string text, string needle) =>
        text.Split(needle).Length - 1;

    // The lines of one job: from "  <job>:" to the next two-space-indented key.
    private static string Job(string workflow, string job)
    {
        var lines = workflow.Split('\n');
        var start = Array.FindIndex(lines, l => l.TrimEnd() == $"  {job}:");
        start.ShouldBeGreaterThanOrEqualTo(0, $"no job {job}");
        var end = Array.FindIndex(lines, start + 1, l => l.Length > 2 && l[0] == ' ' && l[1] == ' ' && l[2] != ' ');
        return string.Join('\n', lines[start..(end < 0 ? lines.Length : end)]);
    }

    // The steps of a job: each starts with a "      - " line.
    private static string[] Steps(string job) => job.Split("\n      - ").Skip(1).ToArray();

    [Fact]
    public void Check_workflow_has_no_secrets_no_write_and_no_pull_request_target()
    {
        var text = Workflow("check.yml");

        text.ShouldNotContain("secrets");
        text.ShouldNotContain("write");
        text.ShouldNotContain("pull_request_target");
        text.ShouldContain("on: pull_request\n");
        text.ShouldContain("contents: read");
    }

    [Fact]
    public void Check_job_never_runs_the_pull_requests_code()
    {
        var text = Workflow("check.yml");
        var check = Job(text, "check");
        var test = Job(text, "test");

        check.ShouldNotContain("dotnet test");
        check.ShouldNotContain("dotnet run");
        check.ShouldContain("ref: ${{ github.base_ref }}");
        var builds = Steps(check).Where(s => s.Contains("dotnet build")).ToList();
        builds.ShouldHaveSingleItem().ShouldContain("working-directory: base");
        Count(check, "dotnet build").ShouldBe(1);
        test.ShouldContain("dotnet test");
        text.ShouldContain("--no-renames");
        text.ShouldContain("diff -z ");
        text.ShouldContain("fetch-depth: 0");
    }

    [Theory]
    [InlineData("check.yml")]
    [InlineData("publish.yml")]
    public void Every_checkout_drops_its_credentials(string file)
    {
        var steps = Steps(Workflow(file)).Where(s => s.Contains("uses: actions/checkout")).ToList();
        steps.ShouldNotBeEmpty();
        foreach (var step in steps) step.ShouldContain("persist-credentials: false");
    }

    [Fact]
    public void Publish_workflow_uses_registry_signing_environment()
    {
        var text = Workflow("publish.yml");
        var build = Job(text, "build");
        var deploy = Job(text, "deploy");

        build.ShouldContain("environment: registry-signing");
        build.ShouldContain("fetch-depth: 0");
        build.ShouldContain("contents: read");
        build.ShouldNotContain("id-token");
        build.ShouldNotContain("pages: write");
        deploy.ShouldContain("name: github-pages");
        deploy.ShouldContain("pages: write");
        deploy.ShouldNotContain("secrets");
        deploy.ShouldNotContain("registry-signing");
        text.ShouldContain("permissions: {}");
    }

    [Fact]
    public void The_signing_secret_appears_only_in_the_sign_step()
    {
        var text = Workflow("publish.yml");

        Count(text, "secrets").ShouldBe(1);
        var signStep = Steps(Job(text, "build")).Single(s => s.Contains("secrets.REGISTRY_SIGNING_KEY"));
        signStep.ShouldContain("sign --index");
        signStep.ShouldNotContain("upload");
    }

    [Theory]
    [InlineData("build")]
    [InlineData("deploy")]
    public void Every_publish_job_pins_every_action_to_a_commit(string job)
    {
        var uses = Regex.Matches(Job(Workflow("publish.yml"), job), @"uses: (\S+)").Select(m => m.Groups[1].Value).ToList();

        uses.ShouldNotBeEmpty();
        foreach (var u in uses) u.ShouldMatch(@"^[\w.-]+/[\w.-]+@[0-9a-f]{40}$");
    }

    [Fact]
    public void The_tool_is_built_before_any_secret_is_present()
    {
        var steps = Steps(Job(Workflow("publish.yml"), "build"));
        var build = Array.FindIndex(steps, s => s.Contains("dotnet build tools/RegistryTool"));
        var sign = Array.FindIndex(steps, s => s.Contains("secrets"));

        build.ShouldBeGreaterThanOrEqualTo(0);
        build.ShouldBeLessThan(sign);
        steps.Where(s => s.Contains("dotnet run")).ShouldBeEmpty();
    }

    [Fact]
    public void The_scope_step_cannot_lose_a_failed_diff()
    {
        var step = Steps(Job(Workflow("check.yml"), "check")).Single(s => s.Contains("--no-renames"));

        step.ShouldNotContain("< <(");
        step.ShouldContain("shell: bash");
        step.ShouldContain("--name-only \"origin/$BASE_REF...HEAD\" > \"$RUNNER_TEMP/changed.z\"");
        step.ShouldContain("done < \"$RUNNER_TEMP/changed.z\"");
    }

    // Uploading the Pages artifact doesn't need it, and it would need pages: read in the signing job.
    [Fact]
    public void Publish_does_not_configure_pages() =>
        Workflow("publish.yml").ShouldNotContain("configure-pages");

    // Re-running an old run would publish an index with a lower sequence, which Ignis refuses.
    [Fact]
    public void Publish_signs_only_the_newest_commit_of_main()
    {
        var steps = Steps(Job(Workflow("publish.yml"), "build"));
        var newest = Array.FindIndex(steps, s => s.Contains("git rev-parse HEAD") && s.Contains("git rev-parse origin/main"));
        var index = Array.FindIndex(steps, s => s.Contains("build-index"));

        newest.ShouldBeGreaterThanOrEqualTo(0);
        newest.ShouldBeLessThan(index);
        steps[newest].ShouldContain("This run is not on the newest commit of main; an older index is not published.");
        steps[newest].ShouldContain("exit 1");
    }

    // Until the first entry is merged there is nothing to publish, and that is not a failure: the run skips with a
    // notice instead of going red on every push and every Monday.
    [Fact]
    public void Publish_skips_with_a_notice_while_there_are_no_entries()
    {
        var text = Workflow("publish.yml");
        var build = Job(text, "build");
        var steps = Steps(build);
        var entries = Array.FindIndex(steps, s => s.Contains("id: entries"));
        var newest = Array.FindIndex(steps, s => s.Contains("git rev-parse origin/main"));

        entries.ShouldBeGreaterThan(newest);
        steps[entries].ShouldContain("compgen -G \"plugins/*.json\"");
        steps[entries].ShouldContain("echo \"any=true\" >> \"$GITHUB_OUTPUT\"");
        steps[entries].ShouldContain("echo \"any=false\" >> \"$GITHUB_OUTPUT\"");
        steps[entries].ShouldContain("::notice::No plugin entries yet; nothing is published.");
        foreach (var step in steps[(entries + 1)..])
            step.ShouldContain("if: steps.entries.outputs.any == 'true'", customMessage: step.Split('\n')[0]);
        build.ShouldContain("\n    outputs:\n      publish: ${{ steps.entries.outputs.any }}\n");
        Job(text, "deploy").ShouldContain("\n    if: needs.build.outputs.publish == 'true'\n");
    }

    [Theory]
    [InlineData("check.yml", "test", 15)]
    [InlineData("check.yml", "check", 20)]
    [InlineData("publish.yml", "build", 15)]
    [InlineData("publish.yml", "deploy", 10)]
    public void Every_job_has_a_time_limit(string file, string job, int minutes) =>
        Job(Workflow(file), job).ShouldContain($"\n    timeout-minutes: {minutes}\n");

    [Theory]
    [InlineData("check.yml")]
    [InlineData("publish.yml")]
    public void No_job_is_without_a_time_limit(string file)
    {
        var text = Workflow(file);
        var jobs = Regex.Matches(text[text.IndexOf("\njobs:\n", StringComparison.Ordinal)..], @"\n  ([\w-]+):\n").Select(m => m.Groups[1].Value).ToList();
        jobs.ShouldNotBeEmpty();
        foreach (var job in jobs) Job(text, job).ShouldContain("timeout-minutes:", customMessage: job);
    }

    // The README check runs even when the entry check fails (the author sees both), but only on a checker that was built.
    [Fact]
    public void Check_and_readme_check_are_separate_steps()
    {
        var steps = Steps(Job(Workflow("check.yml"), "check"));
        var build = steps.Single(s => s.Contains("dotnet build tools/RegistryTool"));
        var check = steps.Single(s => s.Contains("RegistryTool.dll\" check"));
        var readme = steps.Single(s => s.Contains("RegistryTool.dll\" readme --check"));

        build.ShouldContain("id: build");
        check.ShouldNotContain("readme");
        readme.ShouldContain("if: ${{ !cancelled() && steps.build.outcome == 'success' }}");
        readme.ShouldContain("working-directory: pr");
    }
}
