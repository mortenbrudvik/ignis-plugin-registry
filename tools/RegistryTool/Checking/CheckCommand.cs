using System.Text;

namespace Ignis.PluginRegistry;

/// <summary><c>RegistryTool check</c>: checks the entries a pull request changes. Exit 0 when fine, 1 when there are problems.</summary>
public static class CheckCommand
{
    public static async Task<int> RunAsync(
        string baseRef, IEntrySource source, EntryChecker checker, TextWriter stdout, string? summaryPath, CancellationToken ct)
    {
        var changed = await source.ChangedAsync(baseRef, ct);
        var ids = await source.OtherIdsAsync(ct);
        var summary = new StringBuilder();
        var failed = false;

        try
        {
            foreach (var file in changed)
            {
                var stem = Path.GetFileNameWithoutExtension(file.FileName);
                var problems = new List<string>();

                if (file.Problem is not null)
                {
                    problems.Add($"plugins/{file.FileName}: {file.Problem}");
                    summary.Append("## ").Append(ReviewSummary.Escape(file.FileName)).Append("\n\n");
                    AppendProblems(summary, problems);
                }
                else if (file.Content is null)
                {
                    summary.Append(ReviewSummary.Removed(stem));
                    continue;
                }
                else
                {
                    problems.AddRange(await CheckFileAsync(file, stem, ids, checker, summary, stdout, ct));
                }

                foreach (var problem in problems) WriteLine(stdout, problem);
                failed |= problems.Count > 0;
            }
        }
        finally
        {
            WriteSummary(summaryPath, summary.ToString(), stdout);
        }

        return failed ? 1 : 0;
    }

    private static async Task<IReadOnlyList<string>> CheckFileAsync(
        ChangedEntry file, string stem, IReadOnlyCollection<string> ids, EntryChecker checker,
        StringBuilder summary, TextWriter stdout, CancellationToken ct)
    {
        RegistryEntry entry;
        try
        {
            entry = EntryJson.Read(EntryJson.Decode(file.Content!));
        }
        catch (InvalidDataException ex)
        {
            summary.Append("## ").Append(ReviewSummary.Escape(stem)).Append("\n\n");
            return Failed(summary, $"plugins/{file.FileName}: {ex.Message}");
        }

        try
        {
            var onMain = file.OnMainContent is null ? null : TryRead(file.OnMainContent);
            var others = ids.Where(i => !string.Equals(i, stem, StringComparison.Ordinal)).ToList();
            // One spelling per entry: what the reviewer reads in the diff is what is listed. The bytes are compared,
            // as build-index compares them, so a file check passes is one publishing accepts.
            IReadOnlyList<string> form = EntryJson.IsCanonical(file.Content!) ? [] : [EntryJson.FormProblem(file.FileName)];
            var report = await checker.CheckAsync(entry, file.FileName, onMain, others, ct, form);
            summary.Append(report.SummaryMarkdown);
            foreach (var warning in report.Warnings) WriteLine(stdout, $"warning: {warning}");
            return report.Problems;
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            summary.Append("## ").Append(ReviewSummary.Escape(stem)).Append("\n\n");
            return Failed(summary, $"plugins/{file.FileName}: the check failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Stranger text may sit inside a problem. One problem is exactly one line: GitHub Actions reads a line that starts
    // with "::" as a workflow command, so no control character (a line break above all) may get through.
    internal static string OneLine(string text) =>
        new(text.Select(c => c < ' ' || c == '\u007f' ? ' ' : c).ToArray());

    private static void WriteLine(TextWriter stdout, string line) => stdout.WriteLine(OneLine(line));

    private static IReadOnlyList<string> Failed(StringBuilder summary, string problem)
    {
        AppendProblems(summary, [problem]);
        return [problem];
    }

    private static void AppendProblems(StringBuilder summary, IReadOnlyList<string> problems)
    {
        summary.Append("**Problems:**\n\n");
        foreach (var p in problems) summary.Append("- ").Append(ReviewSummary.Escape(p)).Append('\n');
        summary.Append('\n');
    }

    private static void WriteSummary(string? path, string text, TextWriter stdout)
    {
        if (path is null || text.Length == 0) return;
        try
        {
            File.AppendAllText(path, text, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteLine(stdout, $"warning: the summary could not be written to {path}: {ex.Message}");
        }
    }

    // The entry on main was checked when it was merged; if it can't be read now, treat the file as new.
    private static RegistryEntry? TryRead(byte[] bytes)
    {
        try { return EntryJson.Read(EntryJson.Decode(bytes)); }
        catch (InvalidDataException) { return null; }
    }
}
