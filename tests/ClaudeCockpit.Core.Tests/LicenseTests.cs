// LicenseTests.cs – Prüft die Lizenzdatei LICENSE im Wurzelordner: Hinweiszeile, dann PolyForm Strict 1.0.0 unverändert
// Zweck: Der Lizenztext ab Zeile 3 darf sich nie ändern (Länge und SHA-256 der Quelle, Version 1.0.0 der PolyForm-Lizenzen).
// Stand: 2026-12-08
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed class LicenseTests
{
    [Fact]
    public void LICENSE_beginnt_mit_dem_Hinweis_und_enthaelt_PolyForm_Strict_unveraendert()
    {
        var path = Path.Combine(Repository.Root(), "LICENSE");
        Assert.True(File.Exists(path), $"Datei fehlt: {path}");
        var text = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");

        var lines = text.Split('\n');
        Assert.Equal("Required Notice: Copyright 2026 SpecialT131 (https://github.com/SpecialT131/ClaudeCockpit)", lines[0]);
        Assert.Equal("", lines[1]);

        var rest = string.Join("\n", lines.Skip(2));
        var bytes = Encoding.UTF8.GetBytes(rest);
        Assert.Equal(3593, bytes.Length);
        Assert.Equal("9eb48619fbc193ab7bb327b090cfcc703000265b83e670f81f231d0b1c43c56e",
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }
}
