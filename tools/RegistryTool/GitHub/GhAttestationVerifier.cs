using System.Text.Json;

namespace Ignis.PluginRegistry;

/// <summary>
/// What verifying a ZIP's build-provenance attestation found. <see cref="SignerWorkflow"/> is the workflow that signed
/// it (the certificate's build signer URI, <c>https://github.com/&lt;owner&gt;/&lt;repo&gt;/&lt;path&gt;@&lt;ref&gt;</c>), for the reviewer.
/// </summary>
public sealed record AttestationResult(bool Verified, string? Commit, string? Ref, string? Problem, string? SignerWorkflow = null);

/// <summary>Callers pass values already checked by EntryRules (a repo as owner/name) and a path they made themselves.</summary>
public interface IAttestationVerifier
{
    Task<AttestationResult> VerifyAsync(string zipPath, string repo, CancellationToken ct);
}

/// <summary>Verifies attestations with `gh attestation verify`, which checks the signature against the repository's workflow identity.</summary>
public sealed class GhAttestationVerifier : IAttestationVerifier
{
    public async Task<AttestationResult> VerifyAsync(string zipPath, string repo, CancellationToken ct)
    {
        if (zipPath.StartsWith('-') || repo.StartsWith('-'))
            return Failed("The ZIP path and repository must not start with \"-\".");

        try
        {
            var (exit, stdout, stderr) = await ProcessRunner.RunAsync("gh", Arguments(zipPath, repo), ct);
            return Parse(exit, stdout, stderr);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new AttestationResult(false, null, null, $"Could not run gh: {ex.Message}");
        }
    }

    // --deny-self-hosted-runners: a ZIP built on the author's own machine (a self-hosted runner) proves only that the
    // author's machine said so; the registry takes builds made on GitHub's runners.
    internal static string[] Arguments(string zipPath, string repo) =>
        ["attestation", "verify", zipPath, "--repo", repo, "--deny-self-hosted-runners", "--format", "json"];

    /// <summary>Verified only when gh succeeded and a result names the commit the package was built from.</summary>
    internal static AttestationResult Parse(int exitCode, string stdout, string stderr)
    {
        if (exitCode != 0)
        {
            var detail = stderr.Trim();
            return Failed($"gh attestation verify failed (exit code {exitCode})" + (detail.Length > 0 ? $": {detail}" : "."));
        }

        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return Failed("gh attestation verify gave unexpected output (not a list of results).");

            // Every result that names a commit counts: if two disagree, which one describes this ZIP can't be told.
            AttestationResult? first = null;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!TryGet(item, out var cert, "verificationResult", "signature", "certificate"))
                    continue;
                var digest = GetString(cert, "sourceRepositoryDigest");
                if (string.IsNullOrEmpty(digest))
                    continue;
                var result = new AttestationResult(true, digest, GetString(cert, "sourceRepositoryRef"), null, GetString(cert, "buildSignerURI"));
                if (first is null)
                    first = result;
                else if (first.Commit != result.Commit)
                    return Failed("The attestations disagree on the commit.");
                else if (first.Ref != result.Ref)
                    return Failed("The attestations disagree on the ref.");
            }
            if (first is not null)
                return first;
        }
        catch (JsonException)
        {
            return Failed("gh attestation verify gave output that is not JSON.");
        }

        return Failed("No attestation names the source commit the package was built from.");
    }

    private static AttestationResult Failed(string problem) => new(false, null, null, problem);

    private static bool TryGet(JsonElement element, out JsonElement found, params string[] path)
    {
        found = element;
        foreach (var name in path)
        {
            if (found.ValueKind != JsonValueKind.Object || !found.TryGetProperty(name, out found))
                return false;
        }
        return true;
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
