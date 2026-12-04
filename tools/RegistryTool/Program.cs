namespace Ignis.PluginRegistry;

internal static class Program
{
    private const string Usage = """
        Usage:
          RegistryTool check [--base <ref>]
          RegistryTool add-version <owner/name> <tag>
          RegistryTool readme [--check]
          RegistryTool format <file>...
          RegistryTool keygen --key-id <id>
          RegistryTool build-index --out <dir> [--sequence <n>]
          RegistryTool sign --index <file> --key-id <id>
          RegistryTool verify --index <file> --keys <dir>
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
                case "readme":
                    return args.Length == 1 || (args.Length == 2 && args[1] == "--check")
                        ? ReadmeCommand.Run("plugins", "README.md", args.Length == 2, Console.Out, Console.Error) : Usage2();
                case "format":
                    return args.Length > 1 ? FormatCommand.Run(args[1..], Console.Out, Console.Error) : Usage2();
                case "keygen":
                    return Options(args[1..], ["--key-id"], [], out var kg)
                        ? IndexCommands.Keygen(kg["--key-id"], "keys", Console.Out, Console.Error) : Usage2();
                case "build-index":
                    if (!Options(args[1..], ["--out"], ["--sequence"], out var bi)
                        || (bi.TryGetValue("--sequence", out var raw) && (!long.TryParse(raw, out var parsed) || parsed < 1)))
                        return Usage2();
                    return await IndexCommands.BuildIndexAsync("plugins", bi["--out"],
                        bi.TryGetValue("--sequence", out var seq) ? long.Parse(seq) : null,
                        TimeProvider.System, Console.Error, CancellationToken.None);
                case "sign":
                    return Options(args[1..], ["--index", "--key-id"], [], out var sg)
                        ? IndexCommands.Sign(sg["--index"], sg["--key-id"], Console.Error) : Usage2();
                case "verify":
                    return Options(args[1..], ["--index", "--keys"], [], out var vf)
                        ? IndexCommands.Verify(vf["--index"], vf["--keys"], Console.Error) : Usage2();
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception ex)
        {
            // Last resort: a failure of the tool itself is exit 1, never an unhandled crash; 2 is for usage.
            Console.Error.WriteLine(FailureMessage(ex));
            return 1;
        }
    }

    // One line, like every problem: the runner parses stderr as well, and a line starting "::" is a workflow command.
    internal static string FailureMessage(Exception ex) => CheckCommand.OneLine($"RegistryTool failed: {ex.Message}");

    private static int Usage2()
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }

    // "--name value" pairs: every required name once, optional ones at most once, nothing else.
    private static bool Options(string[] args, string[] required, string[] optional, out Dictionary<string, string> values)
    {
        values = new Dictionary<string, string>();
        for (var i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !(required.Contains(args[i]) || optional.Contains(args[i])) || values.ContainsKey(args[i]))
                return false;
            values[args[i]] = args[i + 1];
        }
        return required.All(values.ContainsKey);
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

        RegistryEntry? existing;
        IReadOnlyCollection<string> otherIds;
        try
        {
            (existing, otherIds) = EntryFolder.Lookup("plugins", repo);
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        try
        {
            var result = await AddVersion.RunAsync(repo, tag, existing, otherIds, new GhReleaseSource(),
                new GhAttestationVerifier(), new GhRepositoryInfo(), TimeProvider.System, CancellationToken.None);
            EntryWriter.Write("plugins", "README.md", result);
            Console.WriteLine($"Wrote plugins/{result.Id}.json (version {result.Versions[0].Version})");
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
