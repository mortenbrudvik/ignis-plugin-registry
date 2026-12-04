using System.Security.Cryptography;
using System.Text;

namespace Ignis.PluginRegistry;

/// <summary>keygen, build-index, sign and verify. Each returns the process exit code: 0 done, 1 refused or failed.</summary>
internal static class IndexCommands
{
    public const string SigningKeyVariable = "REGISTRY_SIGNING_KEY";

    public static int Keygen(string keyId, string keysDir, TextWriter stdout, TextWriter stderr)
    {
        if (!IndexSigner.IsValidKeyId(keyId))
        {
            stderr.WriteLine("The key id may only hold letters, digits, '.', '_' and '-' (1 to 64 characters).");
            return 1;
        }
        var path = Path.Combine(keysDir, keyId + ".pem");
        if (File.Exists(path))
        {
            stderr.WriteLine($"{path} already exists; a key is never replaced.");
            return 1;
        }
        var (privatePem, publicPem) = IndexSigner.GenerateKey();
        Directory.CreateDirectory(keysDir);
        try
        {
            // CreateNew: if a file appears between the check above and here, nothing is replaced.
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            file.Write(new UTF8Encoding(false).GetBytes(publicPem.Replace("\r\n", "\n")));
        }
        catch (IOException) when (File.Exists(path))
        {
            stderr.WriteLine($"{path} already exists; a key is never replaced.");
            return 1;
        }
        // The private key goes to stdout only: the caller stores it as the secret.
        stdout.Write(privatePem);
        stderr.WriteLine($"Wrote the public key to {path}. The private key is printed once; store it as the secret {SigningKeyVariable}.");
        return 0;
    }

    public static async Task<int> BuildIndexAsync(
        string pluginsDir, string outDir, long? sequence, TimeProvider time, TextWriter stderr, CancellationToken ct,
        long maxBytes = IndexBuilder.MaxBytes)
    {
        if (!Directory.Exists(pluginsDir))
        {
            stderr.WriteLine($"The folder {pluginsDir} does not exist; an index of nothing is not built.");
            return 1;
        }
        if (sequence is < 1)
        {
            stderr.WriteLine("The sequence must be 1 or more.");
            return 1;
        }
        var loaded = EntryFolder.LoadAll(pluginsDir);
        var problems = new List<string>(EntryFolder.FormProblems(pluginsDir));
        foreach (var (file, entry) in loaded)
        {
            var others = loaded.Where(l => l.FileName != file).Select(l => Path.GetFileNameWithoutExtension(l.FileName)).ToList();
            problems.AddRange(EntryRules.CheckListed(entry, file, others));
        }
        if (problems.Count > 0)
        {
            stderr.WriteLine("The index was not built; fix these entries first:");
            foreach (var problem in problems)
                stderr.WriteLine($"  {problem}");
            return 1;
        }

        long number;
        if (sequence is { } given)
            number = given;
        else
        {
            try
            {
                number = await CommitCountAsync(ct);
            }
            catch (InvalidOperationException ex)
            {
                stderr.WriteLine(ex.Message);
                return 1;
            }
        }
        var bytes = IndexBuilder.Build(loaded.Select(l => l.Entry).ToList(), number, time.GetUtcNow());
        if (bytes.Length > maxBytes)
        {
            stderr.WriteLine($"The index would be {bytes.Length} bytes, more than the {maxBytes} allowed (Ignis downloads at most 5 MB); it was not built.");
            return 1;
        }
        var dir = Path.Combine(outDir, "v1");
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, "index.json"), bytes, ct);
        return 0;
    }

    /// <summary>Reads <c>git rev-parse --is-shallow-repository</c>: only an exit 0 with "false" lets the history be counted.</summary>
    internal static string? ShallowProblem(int exit, string stdout) =>
        exit == 0 && stdout.Trim() == "false"
            ? null
            : exit == 0 && stdout.Trim() == "true"
                ? "The clone is shallow; the sequence needs the full history (fetch-depth: 0)."
                : "Could not tell whether the clone is shallow (git rev-parse --is-shallow-repository); not guessing a sequence.";

    private static async Task<long> CommitCountAsync(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        var shallow = await ProcessRunner.RunAsync("git", ["rev-parse", "--is-shallow-repository"], limit.Token, GitEntrySource.GitEnvironment);
        if (ShallowProblem(shallow.ExitCode, shallow.Stdout) is { } problem)
            throw new InvalidOperationException(problem);
        var (exit, stdout, stderr) = await ProcessRunner.RunAsync("git", ["rev-list", "--count", "HEAD"], limit.Token, GitEntrySource.GitEnvironment);
        if (exit != 0 || !long.TryParse(stdout.Trim(), out var count) || count < 1)
            throw new InvalidOperationException($"git rev-list --count HEAD failed: {stderr.Trim()}");
        return count;
    }

    public static int Sign(string indexPath, string keyId, TextWriter stderr)
    {
        var key = Environment.GetEnvironmentVariable(SigningKeyVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            stderr.WriteLine($"{SigningKeyVariable} is not set; it holds the private key PEM.");
            return 1;
        }
        if (!IndexSigner.IsValidKeyId(keyId))
        {
            stderr.WriteLine("The key id may only hold letters, digits, '.', '_' and '-' (1 to 64 characters).");
            return 1;
        }
        try
        {
            var signature = IndexSigner.Sign(File.ReadAllBytes(indexPath), key, keyId);
            File.WriteAllBytes(indexPath + ".sig", signature);
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            stderr.WriteLine(ex.Message);
            return 1;
        }
    }

    public static int Verify(string indexPath, string keysDir, TextWriter stderr)
    {
        var keys = new Dictionary<string, string>();
        if (Directory.Exists(keysDir))
            foreach (var path in Directory.GetFiles(keysDir, "*.pem"))
                keys[Path.GetFileNameWithoutExtension(path)] = File.ReadAllText(path);

        var sigPath = indexPath + ".sig";
        if (!File.Exists(indexPath) || !File.Exists(sigPath))
        {
            stderr.WriteLine($"{(File.Exists(indexPath) ? sigPath : indexPath)} does not exist.");
            return 1;
        }
        var reason = IndexSigner.Check(File.ReadAllBytes(indexPath), File.ReadAllBytes(sigPath), keys);
        if (reason is null)
            return 0;
        stderr.WriteLine($"The index is not valid: {reason}");
        return 1;
    }
}
