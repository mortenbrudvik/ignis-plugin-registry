namespace Ignis.PluginRegistry;

/// <summary>The entry files in a plugins folder, as add-version needs them.</summary>
public static class EntryFolder
{
    /// <summary>
    /// The entry that names <paramref name="repo"/> (null if none) and the ids (file name stems) of all the others.
    /// An unreadable file or two files naming one repo stop the command: skipping either would hide an entry.
    /// </summary>
    public static (RegistryEntry? Existing, IReadOnlyCollection<string> OtherIds) Lookup(string pluginsDir, string repo)
    {
        RegistryEntry? existing = null;
        string? existingFile = null;
        var otherIds = new List<string>();
        var files = Directory.Exists(pluginsDir) ? Directory.GetFiles(pluginsDir, "*.json").Order(StringComparer.Ordinal) : Enumerable.Empty<string>();
        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            RegistryEntry entry;
            try
            {
                entry = EntryJson.Read(File.ReadAllText(path));
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidOperationException($"plugins/{name} is not valid: {ex.Message}");
            }

            if (string.Equals(entry.Repo, repo, StringComparison.OrdinalIgnoreCase))
            {
                if (existingFile is not null)
                    throw new InvalidOperationException($"plugins/{existingFile} and plugins/{name} both name the repo {repo}; a repository has one entry.");
                existing = entry;
                existingFile = name;
            }
            else
                otherIds.Add(Path.GetFileNameWithoutExtension(path));
        }
        return (existing, otherIds);
    }
}
