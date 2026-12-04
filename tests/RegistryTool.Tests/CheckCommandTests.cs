using Shouldly;

namespace Ignis.PluginRegistry;

public class CheckCommandTests
{
    private sealed class FakeSource(IReadOnlyList<ChangedEntry> changed, params string[] ids) : IEntrySource
    {
        public IReadOnlyCollection<string>? Ids { get; init; }
        public Task<IReadOnlyList<ChangedEntry>> ChangedAsync(string baseRef, CancellationToken ct) => Task.FromResult(changed);
        public Task<IReadOnlyCollection<string>> OtherIdsAsync(CancellationToken ct) => Task.FromResult(Ids ?? ids);
    }

    // Enumerating it fails: the first file that needs the other ids makes its check throw.
    private sealed class ThrowingIds(Exception ex) : IReadOnlyCollection<string>
    {
        public int Count => 1;
        public IEnumerator<string> GetEnumerator() => throw ex;
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class NoReleases : IReleaseSource
    {
        public Task<ReleaseLookup> FindZipAsync(string repo, string tag, CancellationToken ct) => Task.FromResult(new ReleaseLookup(null, "x"));
        public Task DownloadAsync(string url, string path, long maxBytes, CancellationToken ct) => throw new InvalidOperationException("no network");
    }

    private sealed class NoRepoInfo : IRepositoryInfo
    {
        public Task<string?> LicenseAsync(string repo, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> CanonicalNameAsync(string repo, CancellationToken ct) => Task.FromResult<string?>(repo);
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
                new EntryChecker(new NoReleases(), new NoAttestations(), new NoRepoInfo()), stdout, summary, CancellationToken.None);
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
    public async Task An_entry_not_in_canonical_form_is_a_problem()
    {
        var entry = EntryJson.Write(EntryRulesTests.Entry() with { Id = "other" }).Replace("\n  ", "\n    ");
        var (exit, output, summary) = await Run(new ChangedEntry("other.json", entry, null));

        exit.ShouldBe(1);
        const string Problem = "plugins/other.json is not in the form RegistryTool writes; run: dotnet run --project tools/RegistryTool -- format plugins/other.json";
        output.Split('\n').Select(l => l.TrimEnd('\r')).ShouldContain(Problem);
        summary.ShouldContain(ReviewSummary.Escape(Problem));
    }

    [Fact]
    public async Task An_entry_in_canonical_form_has_no_form_problem()
    {
        var entry = EntryJson.Write(EntryRulesTests.Entry() with { Id = "other" });
        var (_, output, _) = await Run(new ChangedEntry("other.json", entry, null));

        output.ShouldNotContain("is not in the form");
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

    private static async Task<(int Exit, string Out, string Summary)> RunWith(IEntrySource source, string summaryPath)
    {
        var stdout = new StringWriter();
        var exit = await CheckCommand.RunAsync("origin/main", source,
            new EntryChecker(new NoReleases(), new NoAttestations(), new NoRepoInfo()), stdout, summaryPath, CancellationToken.None);
        return (exit, stdout.ToString(), File.ReadAllText(summaryPath));
    }

    [Fact]
    public async Task A_checker_that_throws_on_the_second_file_is_a_problem_and_the_first_section_stays()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        try
        {
            var entry = EntryJson.Write(EntryRulesTests.Entry() with { Id = "other" });
            var source = new FakeSource([new ChangedEntry("gone.json", null, "{}"), new ChangedEntry("other.json", entry, null)])
            { Ids = new ThrowingIds(new InvalidOperationException("boom")) };

            var (exit, output, summary) = await RunWith(source, path);

            exit.ShouldBe(1);
            summary.ShouldContain("removed");
            summary.ShouldContain("the check failed");
            output.ShouldContain("plugins/other.json: the check failed");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Summary_is_written_in_a_finally_when_the_run_is_cancelled()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var entry = EntryJson.Write(EntryRulesTests.Entry() with { Id = "other" });
            var source = new FakeSource([new ChangedEntry("gone.json", null, "{}"), new ChangedEntry("other.json", entry, null)])
            { Ids = new ThrowingIds(new OperationCanceledException(cts.Token)) };

            await Should.ThrowAsync<OperationCanceledException>(() => CheckCommand.RunAsync("origin/main", source,
                new EntryChecker(new NoReleases(), new NoAttestations(), new NoRepoInfo()), new StringWriter(), path, cts.Token));

            File.ReadAllText(path).ShouldContain("removed");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task A_problem_with_a_line_break_prints_as_one_line_never_starting_with_colons()
    {
        var entry = EntryJson.Write(EntryRulesTests.Entry() with { Id = "a\n::error::x" });
        var (exit, output, _) = await Run(new ChangedEntry("other.json", entry, null));

        exit.ShouldBe(1);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        lines.ShouldNotBeEmpty();
        lines.ShouldAllBe(l => l.StartsWith("plugins/") || l.StartsWith("warning: "));
        output.ShouldContain("::error::x");
    }
}
