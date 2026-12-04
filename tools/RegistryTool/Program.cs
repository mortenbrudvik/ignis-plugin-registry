namespace Ignis.PluginRegistry;

internal static class Program
{
    private const string Usage = """
        Usage:
          RegistryTool check [--base <ref>]
          RegistryTool add-version <owner/name> <tag>
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            switch (args.FirstOrDefault())
            {
                case "check":
                    return await CheckAsync(args[1..]);
                case "add-version":
                    return await AddVersionAsync(args[1..]);
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception ex)
        {
            // Last resort: a failure of the tool itself is exit 1, never an unhandled crash; 2 is for usage.
            Console.Error.WriteLine($"RegistryTool failed: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> CheckAsync(string[] args)
    {
        var baseRef = "origin/main";
        if (args.Length == 2 && args[0] == "--base") baseRef = args[1];
        else if (args.Length != 0)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var checker = new EntryChecker(new GhReleaseSource(), new GhAttestationVerifier());
        var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        return await CheckCommand.RunAsync(baseRef, new GitEntrySource(), checker, Console.Out,
            string.IsNullOrEmpty(summary) ? null : summary, CancellationToken.None);
    }

    private static async Task<int> AddVersionAsync(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
        var (repo, tag) = (args[0], args[1]);
        if (repo.StartsWith('-') || tag.StartsWith('-'))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var files = Directory.Exists("plugins") ? Directory.GetFiles("plugins", "*.json") : [];
        RegistryEntry? existing = null;
        var otherIds = new List<string>();
        foreach (var file in files)
        {
            var entry = EntryJson.Read(await File.ReadAllTextAsync(file));
            if (string.Equals(entry.Repo, repo, StringComparison.OrdinalIgnoreCase))
                existing = entry;
            else
                otherIds.Add(Path.GetFileNameWithoutExtension(file));
        }

        try
        {
            var result = await AddVersion.RunAsync(repo, tag, existing, otherIds, new GhReleaseSource(),
                new GhAttestationVerifier(), new GhRepositoryInfo(), TimeProvider.System, CancellationToken.None);
            Directory.CreateDirectory("plugins");
            await File.WriteAllTextAsync(Path.Combine("plugins", result.Id + ".json"), EntryJson.Write(result));
            UpdateReadme();
            Console.WriteLine($"Wrote plugins/{result.Id}.json (version {result.Versions[0].Version})");
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    // Task 9 wires ReadmeTable here, to rewrite the README's plugin table after an entry changes.
    private static void UpdateReadme()
    {
    }
}
