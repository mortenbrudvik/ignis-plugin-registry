namespace Ignis.PluginRegistry;

/// <summary>The entry files in a plugins folder, as add-version needs them.</summary>
public static class EntryFolder
{
    /// <summary>Every entry file in the folder, in file name order. An unreadable file stops the command: skipping it would hide an entry.</summary>
    public static IReadOnlyList<(string FileName, RegistryEntry Entry)> LoadAll(string pluginsDir)
    {
        var loaded = new List<(string, RegistryEntry)>();
        var files = Directory.Exists(pluginsDir) ? Directory.GetFiles(pluginsDir, "*.json").Order(StringComparer.Ordinal) : Enumerable.Empty<string>();
        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            try
            {
                loaded.Add((name, EntryJson.Read(File.ReadAllText(path))));
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidOperationException($"plugins/{name} is not valid: {ex.Message}");
            }
        }
        return loaded;
    }

    /// <summary>
    /// The files whose bytes are not exactly what <see cref="EntryJson.Write"/> gives (UTF-8 without a byte order
    /// mark), as problems naming the format command. Only readable files are listed; LoadAll refuses the others.
    /// </summary>
    public static IReadOnlyList<string> FormProblems(string pluginsDir)
    {
        var problems = new List<string>();
        var utf8 = new System.Text.UTF8Encoding(false);
        var files = Directory.Exists(pluginsDir) ? Directory.GetFiles(pluginsDir, "*.json").Order(StringComparer.Ordinal) : Enumerable.Empty<string>();
        foreach (var path in files)
        {
            var bytes = File.ReadAllBytes(path);
            try
            {
                var canonical = utf8.GetBytes(EntryJson.Write(EntryJson.Read(File.ReadAllText(path))));
                if (!bytes.AsSpan().SequenceEqual(canonical))
                    problems.Add(EntryJson.FormProblem(Path.GetFileName(path)));
            }
            catch (InvalidDataException)
            {
                // Reported by LoadAll.
            }
        }
        return problems;
    }

    /// <summary>
    /// The entry that names <paramref name="repo"/> (null if none) and the ids (file name stems) of all the others.
    /// Two files naming one repo stop the command, as an unreadable file does.
    /// </summary>
    public static (RegistryEntry? Existing, IReadOnlyCollection<string> OtherIds) Lookup(string pluginsDir, string repo)
    {
        RegistryEntry? existing = null;
        string? existingFile = null;
        var otherIds = new List<string>();
        foreach (var (name, entry) in LoadAll(pluginsDir))
        {
            if (string.Equals(entry.Repo, repo, StringComparison.OrdinalIgnoreCase))
            {
                if (existingFile is not null)
                    throw new InvalidOperationException($"plugins/{existingFile} and plugins/{name} both name the repo {repo}; a repository has one entry.");
                existing = entry;
                existingFile = name;
            }
            else
                otherIds.Add(Path.GetFileNameWithoutExtension(name));
        }
        return (existing, otherIds);
    }
}
