using System.Text;

namespace Ignis.PluginRegistry;

/// <summary>
/// <c>format &lt;file&gt;...</c>: rewrites entry files into the form <see cref="EntryJson.Write"/> gives (UTF-8 without a
/// byte order mark, LF). Every file is read first: if one can't be read as an entry, nothing is written.
/// </summary>
internal static class FormatCommand
{
    public static int Run(IReadOnlyList<string> paths, TextWriter stdout, TextWriter stderr)
    {
        var utf8 = new UTF8Encoding(false);
        var rewrites = new List<(string Path, byte[] Bytes)>();
        var failed = false;
        foreach (var path in paths)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                var canonical = utf8.GetBytes(EntryJson.Write(EntryJson.Read(utf8.GetString(StripBom(bytes)))));
                if (!bytes.AsSpan().SequenceEqual(canonical))
                    rewrites.Add((path, canonical));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                stderr.WriteLine(CheckCommand.OneLine($"{path}: {ex.Message}"));
                failed = true;
            }
        }

        if (failed)
        {
            stderr.WriteLine("Nothing was written; fix the files above first.");
            return 1;
        }

        foreach (var (path, bytes) in rewrites)
        {
            File.WriteAllBytes(path, bytes);
            stdout.WriteLine($"Formatted {path}");
        }
        if (rewrites.Count == 0)
            stdout.WriteLine("Every file is already in canonical form.");
        return 0;
    }

    private static byte[] StripBom(byte[] bytes) => bytes is [0xEF, 0xBB, 0xBF, ..] ? bytes[3..] : bytes;
}
