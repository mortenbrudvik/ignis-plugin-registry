namespace Ignis.PluginRegistry;

/// <summary>The <c>readme</c> command: rewrites the plugin table in README.md, or with <c>--check</c> only says whether it is current.</summary>
internal static class ReadmeCommand
{
    public static int Run(string pluginsDir, string readmePath, bool check, TextWriter stdout, TextWriter stderr)
    {
        try
        {
            var current = File.ReadAllText(readmePath);
            var updated = ReadmeTable.Apply(current, ReadmeTable.Render(EntryFolder.LoadAll(pluginsDir).Select(l => l.Entry).ToList()));
            if (check)
            {
                if (updated == current) return 0;
                stderr.WriteLine("README.md is out of date; run: dotnet run --project tools/RegistryTool -- readme");
                return 1;
            }
            if (updated != current)
                File.WriteAllText(readmePath, updated, new System.Text.UTF8Encoding(false));
            stdout.WriteLine("README.md is up to date.");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(ex.Message);
            return 1;
        }
    }
}

/// <summary>Writes an entry file and then the README table that lists it.</summary>
internal static class EntryWriter
{
    public static void Write(string pluginsDir, string readmePath, RegistryEntry entry)
    {
        Directory.CreateDirectory(pluginsDir);
        File.WriteAllText(Path.Combine(pluginsDir, entry.Id + ".json"), EntryJson.Write(entry), new System.Text.UTF8Encoding(false));
        var current = File.ReadAllText(readmePath);
        var table = ReadmeTable.Render(EntryFolder.LoadAll(pluginsDir).Select(l => l.Entry).ToList());
        File.WriteAllText(readmePath, ReadmeTable.Apply(current, table), new System.Text.UTF8Encoding(false));
    }
}
