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

        foreach (var file in changed)
        {
            var stem = Path.GetFileNameWithoutExtension(file.FileName);
            if (file.Content is null)
            {
                summary.Append(ReviewSummary.Removed(stem));
                continue;
            }

            IReadOnlyList<string> problems;
            try
            {
                var entry = EntryJson.Read(file.Content);
                var onMain = file.OnMainContent is null ? null : TryRead(file.OnMainContent);
                var others = ids.Where(i => !string.Equals(i, stem, StringComparison.Ordinal)).ToList();
                var report = await checker.CheckAsync(entry, file.FileName, onMain, others, ct);
                summary.Append(report.SummaryMarkdown);
                problems = report.Problems;
                foreach (var warning in report.Warnings) stdout.WriteLine($"warning: {warning}");
            }
            catch (InvalidDataException ex)
            {
                problems = [$"plugins/{file.FileName}: {ex.Message}"];
                summary.Append("## ").Append(ReviewSummary.Escape(stem)).Append("\n\n**Problems:**\n\n- ")
                    .Append(ReviewSummary.Escape(problems[0])).Append("\n\n");
            }

            foreach (var problem in problems) stdout.WriteLine(problem);
            failed |= problems.Count > 0;
        }

        if (summaryPath is not null && summary.Length > 0)
            await File.AppendAllTextAsync(summaryPath, summary.ToString(), new UTF8Encoding(false), ct);

        return failed ? 1 : 0;
    }

    // The entry on main was checked when it was merged; if it can't be read now, treat the file as new.
    private static RegistryEntry? TryRead(string json)
    {
        try { return EntryJson.Read(json); }
        catch (InvalidDataException) { return null; }
    }
}
