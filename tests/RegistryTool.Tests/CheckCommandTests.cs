using Shouldly;

namespace Ignis.PluginRegistry;

public class CheckCommandTests
{
    private sealed class FakeSource(IReadOnlyList<ChangedEntry> changed, params string[] ids) : IEntrySource
    {
        public Task<IReadOnlyList<ChangedEntry>> ChangedAsync(string baseRef, CancellationToken ct) => Task.FromResult(changed);
        public Task<IReadOnlyCollection<string>> OtherIdsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyCollection<string>>(ids);
    }

    private sealed class NoReleases : IReleaseSource
    {
        public Task<ReleaseLookup> FindZipAsync(string repo, string tag, CancellationToken ct) => Task.FromResult(new ReleaseLookup(null, "x"));
        public Task DownloadAsync(string url, string path, long maxBytes, CancellationToken ct) => throw new InvalidOperationException("no network");
    }

    private sealed class NoAttestations : IAttestationVerifier
    {
        public Task<AttestationResult> VerifyAsync(string zipPath, string repo, CancellationToken ct) => Task.FromResult(new AttestationResult(false, null, null, "none"));
    }

    private static async Task<(int Exit, string Out, string Summary)> Run(params ChangedEntry[] changed)
    {
        var summary = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        try
        {
            var stdout = new StringWriter();
            var exit = await CheckCommand.RunAsync("origin/main", new FakeSource(changed, "other.one"),
                new EntryChecker(new NoReleases(), new NoAttestations()), stdout, summary, CancellationToken.None);
            return (exit, stdout.ToString(), File.Exists(summary) ? File.ReadAllText(summary) : "");
        }
        finally { File.Delete(summary); }
    }

    [Fact]
    public async Task Nothing_changed_exits_zero()
    {
        var (exit, _, _) = await Run();
        exit.ShouldBe(0);
    }

    [Fact]
    public async Task Removed_file_is_listed_and_needs_no_checks()
    {
        var (exit, _, summary) = await Run(new ChangedEntry("gone.json", null, "{}"));
        exit.ShouldBe(0);
        summary.ShouldContain("gone");
        summary.ShouldContain("removed");
    }

    [Fact]
    public async Task Unreadable_entry_is_a_problem_line()
    {
        var (exit, output, _) = await Run(new ChangedEntry("bad.json", "not json", null));
        exit.ShouldBe(1);
        output.ShouldContain("plugins/bad.json: ");
    }

    [Fact]
    public async Task Entry_problems_print_as_plain_lines_and_exit_one()
    {
        var entry = EntryJson.Write(EntryRulesTests.Entry());
        var (exit, output, _) = await Run(new ChangedEntry("other.json", entry, null));
        exit.ShouldBe(1);
        output.ShouldContain("plugins/other.json: ");
        output.ShouldContain("must equal the file name");
    }

    [Fact]
    public async Task A_file_that_is_not_an_entry_is_a_problem()
    {
        var (exit, output, _) = await Run(new ChangedEntry("notes.txt", "x", null, GitEntrySource.NotAnEntry));
        exit.ShouldBe(1);
        output.ShouldContain("plugins/notes.txt: Only plugins/<id>.json files belong in plugins/.");
    }

    [Fact]
    public async Task Summary_is_written_even_when_a_later_file_makes_the_checker_throw()
    {
        var entry = EntryJson.Write(EntryRulesTests.Entry() with { Id = "other" });
        var (exit, output, summary) = await Run(
            new ChangedEntry("gone.json", null, "{}"),
            new ChangedEntry("other.json", entry, null));
        summary.ShouldContain("removed");
        exit.ShouldBe(1);
        output.ShouldContain("plugins/other.json: ");
    }
}
