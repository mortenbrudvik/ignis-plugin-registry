using Shouldly;

namespace Ignis.PluginRegistry;

public class EntryFolderTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "entry-folder-" + Guid.NewGuid().ToString("N"));

    public EntryFolderTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    private void Put(string file, string repo) =>
        File.WriteAllText(Path.Combine(dir, file), EntryJson.Write(new RegistryEntry(Path.GetFileNameWithoutExtension(file), repo, "MIT", null, [])));

    [Fact]
    public void Finds_the_entry_by_repo_ignoring_case_and_lists_the_other_ids()
    {
        Put("a.json", "x/a");
        Put("b.json", "x/b");
        var (existing, others) = EntryFolder.Lookup(dir, "X/B");
        existing!.Id.ShouldBe("b");
        others.ShouldBe(["a"]);
    }

    [Fact]
    public void A_missing_folder_is_empty()
    {
        var (existing, others) = EntryFolder.Lookup(Path.Combine(dir, "none"), "x/a");
        existing.ShouldBeNull();
        others.ShouldBeEmpty();
    }

    [Fact]
    public void A_malformed_file_stops_and_is_named()
    {
        Put("a.json", "x/a");
        File.WriteAllText(Path.Combine(dir, "broken.json"), "{ nope");
        var ex = Should.Throw<InvalidOperationException>(() => EntryFolder.Lookup(dir, "x/a"));
        ex.Message.ShouldStartWith("plugins/broken.json is not valid: ");
    }

    [Fact]
    public void Two_files_for_one_repo_are_refused_naming_both()
    {
        Put("a.json", "x/a");
        Put("b.json", "X/A");
        var ex = Should.Throw<InvalidOperationException>(() => EntryFolder.Lookup(dir, "x/a"));
        ex.Message.ShouldContain("plugins/a.json");
        ex.Message.ShouldContain("plugins/b.json");
    }
}
