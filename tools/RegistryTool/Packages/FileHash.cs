using System.Security.Cryptography;

namespace Ignis.PluginRegistry;

internal static class FileHash
{
    /// <summary>The SHA-256 of a file as lowercase hex, the form entries list.</summary>
    public static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
    }
}
