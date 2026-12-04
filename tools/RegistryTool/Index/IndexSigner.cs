using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ignis.PluginRegistry;

/// <summary>Signs and verifies the index: ECDSA P-256 with SHA-256, the signature as 64 bytes (IEEE P1363), in a small JSON file.</summary>
public static partial class IndexSigner
{
    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}\\z")] private static partial Regex KeyIdPattern();

    /// <summary>A key id names <c>keys/&lt;id&gt;.pem</c>, so it can't be a path.</summary>
    public static bool IsValidKeyId(string keyId) => KeyIdPattern().IsMatch(keyId) && keyId is not ("." or "..");

    // ImportFromPem replaces the curve the object was created with, so the curve is read back after the import.
    private static bool IsP256(ECDsa key) => key.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7";

    public static (string PrivatePem, string PublicPem) GenerateKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        // Both end with a line feed, like the files they are stored in.
        return (key.ExportPkcs8PrivateKeyPem() + "\n", key.ExportSubjectPublicKeyInfoPem() + "\n");
    }

    /// <summary>The bytes of the signature file. Fails (without naming the key) if the key is unusable or the signature does not verify against its own public key.</summary>
    public static byte[] Sign(byte[] index, string privateKeyPem, string keyId)
    {
        if (!IsValidKeyId(keyId))
            throw new ArgumentException("The key id may only hold letters, digits, '.', '_' and '-' (1 to 64 characters).", nameof(keyId));

        using var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(privateKeyPem);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw new InvalidOperationException("The signing key is not a valid private key PEM.");
        }
        if (!IsP256(key))
            throw new ArgumentException("The signing key is not a P-256 key.", nameof(privateKeyPem));

        var signature = key.SignData(index, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        // Written by hand: a key id has no characters that need escaping, and base64 is plain ASCII ("+" stays "+").
        var file = Encoding.UTF8.GetBytes($"{{\"keyId\":\"{keyId}\",\"signature\":\"{Convert.ToBase64String(signature)}\"}}\n");

        if (!Verify(index, file, new Dictionary<string, string> { [keyId] = key.ExportSubjectPublicKeyInfoPem() }))
            throw new InvalidOperationException("The signature did not verify with the public key of the signing key.");
        return file;
    }

    /// <summary>True only for a good signature by a known key. Takes untrusted input, so it never throws.</summary>
    public static bool Verify(byte[] index, byte[] signatureFile, IReadOnlyDictionary<string, string> publicKeysPem) =>
        Check(index, signatureFile, publicKeysPem) is null;

    /// <summary>Why verification fails (one line), or null when the signature is good.</summary>
    internal static string? Check(byte[] index, byte[] signatureFile, IReadOnlyDictionary<string, string> publicKeysPem)
    {
        try
        {
            using var doc = JsonDocument.Parse(signatureFile);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("keyId", out var idElement) || idElement.ValueKind != JsonValueKind.String
                || !doc.RootElement.TryGetProperty("signature", out var sigElement) || sigElement.ValueKind != JsonValueKind.String)
                return "the signature file has no keyId and signature.";

            var keyId = idElement.GetString()!;
            if (!IsValidKeyId(keyId))
                return "the signature file's key id is not valid.";
            if (!publicKeysPem.TryGetValue(keyId, out var pem))
                return $"the index is signed with the key \"{keyId}\", which is not among the known keys.";

            var signature = Convert.FromBase64String(sigElement.GetString()!);
            if (signature.Length != 64)
                return "the signature is not 64 bytes.";

            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            if (!IsP256(key))
                return "the public key is not a P-256 key.";
            return key.VerifyData(index, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                ? null
                : "the signature does not match the index.";
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or CryptographicException or InvalidOperationException)
        {
            return "the signature file or the key could not be read.";
        }
    }
}
