using System.Diagnostics;
using System.Text;

namespace Ignis.PluginRegistry;

/// <summary>Runs a program and collects what it wrote. Arguments are passed one by one, never joined into a command line.</summary>
internal static class ProcessRunner
{
    private static string ResolveOnPath(string file) =>
        Resolve(file, Environment.GetEnvironmentVariable("PATH") ?? "", Environment.GetEnvironmentVariable("PATHEXT") ?? "",
            OperatingSystem.IsWindows(), File.Exists, Path.PathSeparator);

    /// <summary>
    /// The absolute path of a program, found only in the directories of PATH. .NET would look in the current directory
    /// first on Unix, and the current directory can hold a program a pull request supplied.
    /// </summary>
    internal static string Resolve(string name, string path, string pathExt, bool isWindows, Func<string, bool> fileExists, char separator)
    {
        if (name.Length == 0 || name != Path.GetFileName(name))
            throw new ArgumentException("Only a bare program name is resolved.", nameof(name));

        var extensions = isWindows
            ? (pathExt.Length == 0 ? ".COM;.EXE;.BAT;.CMD" : pathExt).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        foreach (var raw in path.Split(separator, StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = raw.Trim().Trim('"');
            if (dir.Length == 0 || !Path.IsPathRooted(dir)) continue;
            var candidates = isWindows ? extensions.Select(e => name + e) : [name];
            foreach (var candidate in candidates)
            {
                var full = Path.Combine(dir, candidate);
                if (fileExists(full)) return full;
            }
        }
        throw new System.ComponentModel.Win32Exception($"{name} was not found on PATH.");
    }

    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(
        string file, IReadOnlyList<string> args, CancellationToken ct,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var (exit, stdout, stderr) = await RunBytesAsync(file, args, ct, environment);
        return (exit, new UTF8Encoding(false).GetString(stdout.AsSpan(stdout is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0)), stderr);
    }

    /// <summary>As <see cref="RunAsync"/>, with what the program wrote to stdout as the bytes it wrote.</summary>
    public static async Task<(int ExitCode, byte[] Stdout, string Stderr)> RunBytesAsync(
        string file, IReadOnlyList<string> args, CancellationToken ct,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo(ResolveOnPath(file))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
            info.Environment[name] = value;

        using var process = new Process { StartInfo = info };
        process.Start();
        process.StandardInput.Close();

        // Both streams are read at once: a full pipe on one would block the program while we wait on the other.
        var stdout = ReadAllAsync(process.StandardOutput.BaseStream, ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, await stdout, await stderr);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
