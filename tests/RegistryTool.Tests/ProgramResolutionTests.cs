using Shouldly;

namespace Ignis.PluginRegistry;

public class ProgramResolutionTests
{
    private static Func<string, bool> Exists(params string[] files) => files.Contains;

    [Fact]
    public void Finds_the_program_in_the_second_path_entry()
    {
        var found = ProcessRunner.Resolve("git", "/a:/b", "", false, Exists(Path.Combine("/b", "git")), ':');
        found.ShouldBe(Path.Combine("/b", "git"));
    }

    [Fact]
    public void A_file_in_the_current_directory_is_not_used()
    {
        var cwd = Directory.GetCurrentDirectory();
        var ex = Should.Throw<System.ComponentModel.Win32Exception>(() =>
            ProcessRunner.Resolve("git", "/a", "", false, Exists(Path.Combine(cwd, "git"), "git", "./git"), ':'));
        ex.Message.ShouldBe("git was not found on PATH.");
    }

    [Fact]
    public void Relative_and_empty_path_entries_are_skipped()
    {
        Should.Throw<System.ComponentModel.Win32Exception>(() =>
            ProcessRunner.Resolve("git", ".::bin:../x", "", false, _ => true, ':'));
    }

    [Fact]
    public void Windows_tries_the_extensions_in_order()
    {
        var dir = Path.GetFullPath("tools");
        var both = ProcessRunner.Resolve("gh", dir, ".COM;.EXE;.CMD", true, Exists(Path.Combine(dir, "gh.CMD"), Path.Combine(dir, "gh.EXE")), ';');
        both.ShouldBe(Path.Combine(dir, "gh.EXE"));
    }

    [Fact]
    public void Not_found_is_a_clear_failure()
    {
        Should.Throw<System.ComponentModel.Win32Exception>(() => ProcessRunner.Resolve("gh", "/a:/b", "", false, _ => false, ':'))
            .Message.ShouldBe("gh was not found on PATH.");
    }

    [Fact]
    public void A_name_with_a_directory_is_not_searched()
    {
        Should.Throw<ArgumentException>(() => ProcessRunner.Resolve("sub/git", "/a", "", false, _ => true, ':'));
    }
}
