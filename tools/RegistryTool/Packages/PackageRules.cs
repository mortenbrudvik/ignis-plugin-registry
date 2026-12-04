using System.IO.Compression;

namespace Ignis.PluginRegistry;

/// <summary>What checking a package found. <see cref="Manifest"/> is null when the manifest could not be read; an empty <see cref="Problems"/> means the package is fine.</summary>
public sealed record PackageResult(string? Id, string? Version, ManifestSnapshot? Manifest, IReadOnlyList<string> Problems);

/// <summary>How large a package may be. The defaults are the Ignis launcher's; tests lower them.</summary>
internal sealed record PackageLimits
{
    public static PackageLimits Default { get; } = new();

    public long MaxTotalSize { get; init; } = 100L * 1024 * 1024;
    public int MaxEntries { get; init; } = 2000;
    public int MaxCompressionRatio { get; init; } = 100;
    public long CompressionRatioMinSize { get; init; } = 1024 * 1024;
}

/// <summary>
/// The rules a plugin's ZIP must follow: a copy of what the Ignis launcher checks when it installs a package, and
/// stricter where that is safe, never looser.
/// </summary>
public static class PackageRules
{
    private const string ManifestFileName = "plugin.json";
    private const string NotAZip = "This file isn't a ZIP.";
    private const string Unreadable = "This package could not be read.";
    private const int MaxManifestSize = 1024 * 1024;

    internal static PackageResult Check(Stream zip, PackageLimits? limits = null)
    {
        limits ??= PackageLimits.Default;
        try
        {
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
            return CheckArchive(archive, limits);
        }
        catch (InvalidDataException)
        {
            return new PackageResult(null, null, null, [NotAZip]);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or OverflowException)
        {
            // Nothing from an untrusted package may escape as an exception.
            return new PackageResult(null, null, null, [Unreadable]);
        }
    }

    public static PackageResult Check(Stream zip) => Check(zip, null);

    /// <summary>The name of an entry as Ignis's unpacking sees it: '/' for '\'.</summary>
    private static string Normalize(ZipArchiveEntry e) => e.FullName.Replace('\\', '/');

    private static PackageResult CheckArchive(ZipArchive archive, PackageLimits limits)
    {
        var problems = new List<string>();
        var entries = archive.Entries.ToList();

        if (entries.Count > limits.MaxEntries)
        {
            problems.Add($"The package holds more than {limits.MaxEntries:N0} files.");
            return new PackageResult(null, null, null, problems);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var e in entries)
        {
            var name = Normalize(e);
            if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Contains(".."))
                problems.Add($"The package holds '{e.FullName}', which is outside the plugin's folder.");

            if (!seen.Add(name))
                problems.Add($"The package holds '{e.FullName}' twice, or under a name that differs only in letter case; Windows could not unpack it unambiguously.");

            if (e.Length >= limits.CompressionRatioMinSize && e.Length > (long)limits.MaxCompressionRatio * e.CompressedLength)
                problems.Add($"'{e.FullName}' would unpack to more than {limits.MaxCompressionRatio} times its packed size.");

            total += e.Length;
        }

        if (total > limits.MaxTotalSize)
            problems.Add($"The package unpacks to more than {FormatSize(limits.MaxTotalSize)}.");

        if (problems.Count > 0)
            return new PackageResult(null, null, null, problems);

        var names = entries.Select(Normalize).ToList();
        var (manifestEntry, folder) = FindManifest(entries);
        if (manifestEntry is null)
        {
            problems.Add("The package has no plugin.json at its root or in its single top folder.");
            return new PackageResult(null, null, null, problems);
        }

        // Read at most the cap plus one byte, whatever the header says.
        var buffer = new byte[MaxManifestSize + 1];
        int length = 0, read;
        using (var s = manifestEntry.Open())
            while (length < buffer.Length && (read = s.Read(buffer, length, buffer.Length - length)) > 0)
                length += read;
        if (length > MaxManifestSize)
        {
            problems.Add("plugin.json is larger than 1 MB.");
            return new PackageResult(null, null, null, problems);
        }

        return ManifestRules.Check(buffer[..length], folder, names);
    }

    /// <summary>plugin.json at the root, else in the single top folder (the file system is case-insensitive, so are we); the folder is the text before the file.</summary>
    private static (ZipArchiveEntry? Entry, string Folder) FindManifest(List<ZipArchiveEntry> entries)
    {
        var root = entries.FirstOrDefault(e => string.Equals(Normalize(e), ManifestFileName, StringComparison.OrdinalIgnoreCase));
        if (root is not null)
            return (root, "");

        var topFolders = entries
            .Select(Normalize)
            .Where(n => n.Contains('/'))
            .Select(n => n[..n.IndexOf('/')])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (topFolders.Count != 1)
            return (null, "");

        var top = topFolders[0];
        var inFolder = entries.FirstOrDefault(e =>
            string.Equals(Normalize(e), top + "/" + ManifestFileName, StringComparison.OrdinalIgnoreCase));
        return (inFolder, top + "/");
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024 * 1024):N0} MB" : $"{bytes:N0} bytes";
}
