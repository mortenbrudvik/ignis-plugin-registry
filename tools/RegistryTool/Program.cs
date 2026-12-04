namespace Ignis.PluginRegistry;

internal static class Program
{
    private const string Usage = """
        Usage:
          RegistryTool check [--base <ref>]
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            switch (args.FirstOrDefault())
            {
                case "check":
                    return await CheckAsync(args[1..]);
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine($"RegistryTool: {ex.Message}");
            return 2;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("RegistryTool: a command took too long and was stopped.");
            return 2;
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
}
