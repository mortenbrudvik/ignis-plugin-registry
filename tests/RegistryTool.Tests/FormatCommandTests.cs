using System.Text;
using Shouldly;

namespace Ignis.PluginRegistry;

public class FormatCommandTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("registry-format").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(text));
        return path;
    }

    private static string Canonical => EntryJson.Write(EntryRulesTests.Entry());

    [Fact]
    public void Format_rewrites_files_into_canonical_form()
    {
        var crlf = Write("a.json", Canonical.Replace("\n", "\r\n"));
        var indented = Write("b.json", Canonical.Replace("\n  ", "\n    "));
        var stdout = new StringWriter();

        FormatCommand.Run([crlf, indented], stdout, TextWriter.Null).ShouldBe(0);

        File.ReadAllBytes(crlf).ShouldBe(Encoding.UTF8.GetBytes(Canonical));
        File.ReadAllBytes(indented).ShouldBe(Encoding.UTF8.GetBytes(Canonical));
        stdout.ToString().ShouldContain("a.json");
    }

    [Fact]
    public void Format_removes_a_byte_order_mark()
    {
        var path = Path.Combine(_dir, "a.json");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Canonical)]);

        FormatCommand.Run([path], TextWriter.Null, TextWriter.Null).ShouldBe(0);

        File.ReadAllBytes(path).ShouldBe(Encoding.UTF8.GetBytes(Canonical));
    }

    [Fact]
    public void Format_leaves_a_canonical_file_alone()
    {
        var path = Write("a.json", Canonical);
        var written = File.GetLastWriteTimeUtc(path);
        File.SetLastWriteTimeUtc(path, written.AddDays(-1));

        FormatCommand.Run([path], TextWriter.Null, TextWriter.Null).ShouldBe(0);

        File.GetLastWriteTimeUtc(path).ShouldBe(written.AddDays(-1));
    }

    [Fact]
    public void Format_refuses_an_unreadable_file_and_writes_nothing()
    {
        var good = Write("a.json", Canonical.Replace("\n", "\r\n"));
        var bad = Write("b.json", Canonical.Replace("\"withdrawn\": null,\n  \"versions\"", "\"witdrawn\": null,\n  \"versions\""));
        var missing = Path.Combine(_dir, "missing.json");
        var stderr = new StringWriter();

        FormatCommand.Run([good, bad, missing], TextWriter.Null, stderr).ShouldBe(1);

        File.ReadAllText(good).ShouldContain("\r\n");
        stderr.ToString().ShouldContain("b.json");
        stderr.ToString().ShouldContain("witdrawn");
        stderr.ToString().ShouldContain("missing.json");
    }
}
