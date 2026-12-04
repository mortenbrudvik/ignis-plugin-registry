using System.Runtime.CompilerServices;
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

    [Fact]
    public void Check_workflow_has_no_secrets_and_no_pull_request_target()
    {
        var text = Workflow("check.yml");

        text.ShouldNotContain("secrets.");
        text.ShouldNotContain("pull_request_target");
        text.ShouldContain("on: pull_request\n");
        text.ShouldContain("contents: read");
        text.ShouldContain("fetch-depth: 0");
        text.ShouldContain("git worktree add \"$RUNNER_TEMP/base\" \"origin/${{ github.base_ref }}\"");
        text.ShouldContain("dotnet run --project \"$RUNNER_TEMP/base/tools/RegistryTool\"");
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
        deploy.ShouldContain("environment:");
        deploy.ShouldContain("name: github-pages");
        deploy.ShouldNotContain("secrets.");
        deploy.ShouldNotContain("registry-signing");
        text.ShouldContain("permissions: {}");
    }

    [Fact]
    public void The_signing_secret_appears_only_in_the_sign_step()
    {
        var text = Workflow("publish.yml");

        Count(text, "secrets.").ShouldBe(1);
        var signStep = text.Split("\n      - ").Single(s => s.Contains("secrets.REGISTRY_SIGNING_KEY"));
        signStep.ShouldContain("sign --index");
        signStep.ShouldNotContain("upload");
    }
}
