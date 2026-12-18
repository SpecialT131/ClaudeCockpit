// UpdateSignature.cs – Prüfung der Signatur eines Update-Manifests
// Stand: 2026-12-15
using System.Security.Cryptography;

namespace ClaudeCockpit.Core.Update;

public enum UpdateSignatureResult { Valid, UnknownKey, Malformed, Invalid }

public static class UpdateSignature
{
    public const int SignatureLength = 64;

    public static string KeyId(ReadOnlySpan<byte> subjectPublicKeyInfo)
        => Convert.ToHexStringLower(SHA256.HashData(subjectPublicKeyInfo))[..16];

    public static UpdateSignatureResult Verify(UpdateManifest manifest, string keyId, string signatureBase64,
        IReadOnlyList<UpdateKey> keys)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(keyId);
        try
        {
            UpdateKey? key = null;
            foreach (var k in keys)
                if (string.Equals(k.Id, keyId, StringComparison.Ordinal)) { key = k; break; }
            if (key is null) return UpdateSignatureResult.UnknownKey;

            if (string.IsNullOrEmpty(signatureBase64)) return UpdateSignatureResult.Malformed;
            Span<byte> signature = stackalloc byte[SignatureLength + 8];
            if (!Convert.TryFromBase64String(signatureBase64, signature, out var written) || written != SignatureLength)
                return UpdateSignatureResult.Malformed;

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(key.SubjectPublicKeyInfo.Span, out _);
            return ecdsa.VerifyData(manifest.ToBytes(), signature[..SignatureLength], HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                ? UpdateSignatureResult.Valid
                : UpdateSignatureResult.Invalid;
        }
        catch (CryptographicException)
        {
            return UpdateSignatureResult.Invalid;
        }
    }
}
