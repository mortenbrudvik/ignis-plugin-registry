using Shouldly;

namespace Ignis.PluginRegistry;

public class GitEntrySourceTests
{
    [Theory]
    [InlineData("plugins/acme.weather.json", true)]
    [InlineData("plugins/a.json", true)]
    [InlineData("plugins/.json", false)]
    [InlineData("plugins/foo.JSON", false)]
    [InlineData("plugins/foo.txt", false)]
    [InlineData("plugins/sub/foo.json", false)]
    [InlineData("other/foo.json", false)]
    public void IsEntryPath_accepts_only_plugins_name_json(string path, bool expected) =>
        GitEntrySource.IsEntryPath(path).ShouldBe(expected);

    [Fact]
    public void ChangedPaths_keeps_every_path_under_plugins()
    {
        GitEntrySource.ChangedPaths("plugins/a.json\nplugins/foo.txt\nplugins/sub/b.json\nREADME.md\n\n")
            .ShouldBe(["plugins/a.json", "plugins/foo.txt", "plugins/sub/b.json"]);
    }

    [Fact]
    public async Task Git_runs_with_one_language()
    {
        // git's messages are read to tell a missing path from a failure, so git must not translate them.
        var (exit, stdout, _) = await ProcessRunner.RunAsync(
            "git", ["-c", "alias.lang=!echo $LC_ALL", "lang"], CancellationToken.None, GitEntrySource.GitEnvironment);
        exit.ShouldBe(0);
        stdout.Trim().ShouldBe("C");
    }

    [Fact]
    public void Show_success_gives_the_content()
    {
        var r = ShowResult.Map(0, "{}", "");
        r.Content.ShouldBe("{}");
        r.Absent.ShouldBeFalse();
        r.Error.ShouldBeNull();
    }

    [Theory]
    [InlineData("fatal: path 'plugins/a.json' does not exist in 'origin/main'")]
    [InlineData("fatal: path 'plugins/a.json' exists on disk, but not in 'HEAD'")]
    public void Show_of_a_missing_path_is_absent_not_an_error(string stderr)
    {
        var r = ShowResult.Map(128, "", stderr);
        r.Absent.ShouldBeTrue();
        r.Error.ShouldBeNull();
    }

    [Theory]
    [InlineData(128, "fatal: invalid object name 'origin/main'.")]
    [InlineData(128, "fatal: not a git repository")]
    [InlineData(1, "")]
    public void Show_failing_otherwise_is_an_error(int exit, string stderr)
    {
        var r = ShowResult.Map(exit, "", stderr);
        r.Absent.ShouldBeFalse();
        r.Error.ShouldNotBeNull();
    }
}
