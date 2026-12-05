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
        GitEntrySource.ChangedPaths("plugins/a.json\0plugins/foo.txt\0plugins/sub/b.json\0README.md\0")
            .ShouldBe(["plugins/a.json", "plugins/foo.txt", "plugins/sub/b.json"]);
    }

    // Without -z git C-quotes such names ("\"plugins/a\\\"b.json\""), and a quoted name doesn't start with plugins/.
    [Fact]
    public void ChangedPaths_keeps_names_with_quotes_tabs_and_line_breaks_intact()
    {
        GitEntrySource.ChangedPaths("plugins/a\"b.json\0plugins/c\td.json\0plugins/e\nf.json\0plugins/g\\h.json\0")
            .ShouldBe(["plugins/a\"b.json", "plugins/c\td.json", "plugins/e\nf.json", "plugins/g\\h.json"]);
    }

    [Fact]
    public void ChangedPaths_keeps_leading_and_trailing_spaces()
    {
        GitEntrySource.ChangedPaths("plugins/ a.json \0").ShouldBe(["plugins/ a.json "]);
    }

    [Fact]
    public void EntryIds_reads_nul_separated_ls_tree_output()
    {
        GitEntrySource.EntryIds("plugins/a.json\0plugins/b\"c.json\0plugins/d\te.json\0plugins/readme.txt\0")
            .ShouldBe(["a", "b\"c", "d\te"]);
    }

    [Fact]
    public void Git_is_asked_for_nul_separated_names()
    {
        GitEntrySource.DiffArguments("origin/main")
            .ShouldBe(["-c", "core.quotepath=false", "diff", "-z", "--name-only", "--no-renames", "origin/main...HEAD", "--", "plugins/"]);
        GitEntrySource.LsTreeArguments
            .ShouldBe(["-c", "core.quotepath=false", "ls-tree", "-z", "--name-only", "HEAD", "plugins/"]);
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
        var r = ShowResult.Map(0, [0x7B, 0x7D], "");
        r.Content.ShouldBe(new byte[] { 0x7B, 0x7D });
        r.Absent.ShouldBeFalse();
        r.Error.ShouldBeNull();
    }

    [Theory]
    [InlineData("fatal: path 'plugins/a.json' does not exist in 'origin/main'")]
    [InlineData("fatal: path 'plugins/a.json' exists on disk, but not in 'HEAD'")]
    public void Show_of_a_missing_path_is_absent_not_an_error(string stderr)
    {
        var r = ShowResult.Map(128, [], stderr);
        r.Absent.ShouldBeTrue();
        r.Error.ShouldBeNull();
    }

    [Theory]
    [InlineData(128, "fatal: invalid object name 'origin/main'.")]
    [InlineData(128, "fatal: not a git repository")]
    [InlineData(1, "")]
    public void Show_failing_otherwise_is_an_error(int exit, string stderr)
    {
        var r = ShowResult.Map(exit, [], stderr);
        r.Absent.ShouldBeFalse();
        r.Error.ShouldNotBeNull();
    }
    [Fact]
    public void Show_reads_the_blob_as_stored() =>
        GitEntrySource.ShowArguments("HEAD:plugins/a.json").ShouldBe(["cat-file", "blob", "HEAD:plugins/a.json"]);

    [Fact]
    public async Task Changed_entries_carry_the_bytes_git_stores_bom_and_all()
    {
        var repo = Path.Combine(Path.GetTempPath(), "registry-git-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        try
        {
            async Task Git(params string[] args)
            {
                var (exit, _, stderr) = await ProcessRunner.RunAsync("git", ["-C", repo, "-c", "core.autocrlf=false",
                    "-c", "user.name=t", "-c", "user.email=t@example.invalid", .. args], CancellationToken.None);
                exit.ShouldBe(0, stderr);
            }

            await Git("init", "-q", "-b", "main");
            File.WriteAllText(Path.Combine(repo, "README.md"), "x\n");
            await Git("add", "-A");
            await Git("commit", "-q", "-m", "base");

            byte[] stored = [0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}', (byte)'\n'];
            Directory.CreateDirectory(Path.Combine(repo, "plugins"));
            File.WriteAllBytes(Path.Combine(repo, "plugins", "a.json"), stored);
            await Git("add", "-A");
            await Git("commit", "-q", "-m", "entry");

            var changed = await new GitEntrySource(repo).ChangedAsync("HEAD~1", CancellationToken.None);

            changed.Count.ShouldBe(1);
            changed[0].FileName.ShouldBe("a.json");
            changed[0].Content.ShouldBe(stored);
            changed[0].OnMainContent.ShouldBeNull();
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(repo, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(repo, true);
        }
    }
}
