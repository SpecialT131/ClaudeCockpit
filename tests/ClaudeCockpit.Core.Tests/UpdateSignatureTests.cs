// UpdateSignatureTests.cs
// Stand: 2026-12-16
using System.Security.Cryptography;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateSignatureTests
{
    private static readonly string Hex = new string('a', 64);

    private static UpdateManifest Manifest(int patch = 1, long size = 2_000_000, string? hex = null)
    {
        var version = new UpdateVersion(1, 5, patch);
        return new UpdateManifest(version, UpdateManifest.ExpectedFileName(version), size, hex ?? Hex);
    }

    private static (ECDsa Key, UpdateKey Public) NewKey(string name)
    {
        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa, new UpdateKey(name, ecdsa.ExportSubjectPublicKeyInfo()));
    }

    private static byte[] Sign(ECDsa key, UpdateManifest manifest,
        DSASignatureFormat format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
        => key.SignData(manifest.ToBytes(), HashAlgorithmName.SHA256, format);

    [Fact]
    public void Verify_gueltig()
    {
        var (key, pub) = NewKey("main");
        using (key)
        {
            var m = Manifest();
            Assert.Equal(UpdateSignatureResult.Valid,
                UpdateSignature.Verify(m, pub.Id, Convert.ToBase64String(Sign(key, m)), [pub]));
        }
    }

    [Fact]
    public void Verify_reserve_zweiter_Schluessel()
    {
        var (k1, p1) = NewKey("main");
        var (k2, p2) = NewKey("reserve");
        using (k1)
        using (k2)
        {
            var m = Manifest();
            Assert.Equal(UpdateSignatureResult.Valid,
                UpdateSignature.Verify(m, p2.Id, Convert.ToBase64String(Sign(k2, m)), [p1, p2]));
        }
    }

    [Fact]
    public void Verify_Manifest_veraendert()
    {
        var (key, pub) = NewKey("main");
        using (key)
        {
            var b64 = Convert.ToBase64String(Sign(key, Manifest()));
            Assert.Equal(UpdateSignatureResult.Invalid, UpdateSignature.Verify(Manifest(size: 2_000_001), pub.Id, b64, [pub]));
            Assert.Equal(UpdateSignatureResult.Invalid, UpdateSignature.Verify(Manifest(patch: 2), pub.Id, b64, [pub]));
            Assert.Equal(UpdateSignatureResult.Invalid, UpdateSignature.Verify(Manifest(hex: new string('b', 64)), pub.Id, b64, [pub]));
        }
    }

    [Fact]
    public void Verify_unbekannte_Id()
    {
        var (key, pub) = NewKey("main");
        using (key)
        {
            var m = Manifest();
            Assert.Equal(UpdateSignatureResult.UnknownKey,
                UpdateSignature.Verify(m, "0123456789abcdef", Convert.ToBase64String(Sign(key, m)), [pub]));
            Assert.Equal(UpdateSignatureResult.UnknownKey,
                UpdateSignature.Verify(m, pub.Id, Convert.ToBase64String(Sign(key, m)), []));
        }
    }


    [Fact]
    public void Verify_Signatur_eines_anderen_Schluessels_ist_Invalid()
    {
        var (k1, p1) = NewKey("main");
        var (k2, p2) = NewKey("reserve");
        using (k1)
        using (k2)
        {
            var m = Manifest();
            // Signatur stammt von k1, angegeben wird aber die Id von k2.
            Assert.Equal(UpdateSignatureResult.Invalid,
                UpdateSignature.Verify(m, p2.Id, Convert.ToBase64String(Sign(k1, m)), [p1, p2]));
        }
    }

    [Fact]
    public void Verify_zufaellige_64_Byte_sind_Invalid()
    {
        var (key, pub) = NewKey("main");
        using (key)
            Assert.Equal(UpdateSignatureResult.Invalid,
                UpdateSignature.Verify(Manifest(), pub.Id, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)), [pub]));
    }

    [Fact]
    public void Verify_null_Argumente_sind_Programmierfehler()
    {
        var (key, pub) = NewKey("main");
        using (key)
        {
            var m = Manifest();
            Assert.Throws<ArgumentNullException>(() => UpdateSignature.Verify(null!, pub.Id, "", [pub]));
            Assert.Throws<ArgumentNullException>(() => UpdateSignature.Verify(m, null!, "", [pub]));
            Assert.Throws<ArgumentNullException>(() => UpdateSignature.Verify(m, pub.Id, "", null!));
        }
    }
    [Fact]
    public void Verify_falsche_Form()
    {
        var (key, pub) = NewKey("main");
        using (key)
        {
            var m = Manifest();
            var der = Sign(key, m, DSASignatureFormat.Rfc3279DerSequence);
            Assert.NotEqual(64, der.Length);
            string[] bad =
            [
                Convert.ToBase64String(der),
                "@@@",
                Convert.ToBase64String(new byte[63]),
                Convert.ToBase64String(new byte[65]),
                "",
            ];
            foreach (var s in bad)
                Assert.Equal(UpdateSignatureResult.Malformed, UpdateSignature.Verify(m, pub.Id, s, [pub]));
            Assert.Equal(UpdateSignatureResult.Malformed, UpdateSignature.Verify(m, pub.Id, null!, [pub]));
        }
    }

    [Fact]
    public void KeyId_ist_SHA256_Praefix()
    {
        var (key, pub) = NewKey("main");
        using (key)
        {
            var spki = key.ExportSubjectPublicKeyInfo();
            var id = UpdateSignature.KeyId(spki);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(spki))[..16], id);
            Assert.Equal(16, id.Length);
            Assert.Equal(id, id.ToLowerInvariant());
            Assert.Equal(id, pub.Id);
        }
    }

    [Fact]
    public void UpdateKey_lehnt_P384_und_Muell_ab()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<ArgumentException>(() => new UpdateKey("x", p384.ExportSubjectPublicKeyInfo()));
        Assert.Throws<ArgumentException>(() => new UpdateKey("x", [1, 2, 3]));
    }

    [Fact]
    public void BuiltIn_gueltig_und_eindeutig()
    {
        var keys = UpdateKeys.BuiltIn;
        foreach (var k in keys)
        {
            using var e = ECDsa.Create();
            e.ImportSubjectPublicKeyInfo(k.SubjectPublicKeyInfo.Span, out _);
            Assert.Equal("1.2.840.10045.3.1.7", e.ExportParameters(false).Curve.Oid.Value);
        }
        Assert.Equal(keys.Count, keys.Select(k => k.Id).Distinct().Count());
        Assert.Same(keys, UpdateKeys.BuiltIn);
    }

    [Fact]
    public void BuiltIn_hat_Haupt_und_Reserve()
    {
        var keys = UpdateKeys.BuiltIn;
        Assert.Equal(2, keys.Count);
        Assert.Equal(["main", "reserve"], keys.Select(k => k.Name).ToArray());
        Assert.NotEqual(keys[0].Id, keys[1].Id);
    }
}
