// UpdateKey.cs – Ein öffentlicher Signaturschlüssel für Updates
// Stand: 2026-12-15
using System.Security.Cryptography;

namespace ClaudeCockpit.Core.Update;

public sealed class UpdateKey
{
    internal const string P256Oid = "1.2.840.10045.3.1.7";

    private readonly byte[] _spki;

    public UpdateKey(string name, byte[] subjectPublicKeyInfo)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(subjectPublicKeyInfo);
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(subjectPublicKeyInfo, out _);
            if (ecdsa.ExportParameters(false).Curve.Oid?.Value != P256Oid)
                throw new ArgumentException("Kein P-256-Schlüssel.", nameof(subjectPublicKeyInfo));
        }
        catch (CryptographicException ex)
        {
            throw new ArgumentException("Kein öffentlicher Schlüssel.", nameof(subjectPublicKeyInfo), ex);
        }
        Name = name;
        _spki = (byte[])subjectPublicKeyInfo.Clone();
        Id = UpdateSignature.KeyId(_spki);
    }

    public string Name { get; }
    public string Id { get; }
    public ReadOnlyMemory<byte> SubjectPublicKeyInfo => _spki;
}
