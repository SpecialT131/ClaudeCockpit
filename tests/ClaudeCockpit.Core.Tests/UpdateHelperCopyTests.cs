// UpdateHelperCopyTests.cs – Kopie des Hilfsprogramms (UpdateHelperCopy.EnsureCopy)
// Zweck: inhaltsgleiches, laufendes (gesperrtes) Ziel wird nicht überschrieben.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateHelperCopyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-helpercopy-" + Guid.NewGuid().ToString("N"));

    public UpdateHelperCopyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Kopiert_ins_neue_Ziel_und_legt_den_Ordner_an()
    {
        var source = Path.Combine(_dir, "quelle.exe");
        File.WriteAllBytes(source, [1, 2, 3]);
        var target = Path.Combine(_dir, "helper", "ziel.exe");
        Assert.True(UpdateHelperCopy.EnsureCopy(source, target));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(target));
    }

    [Fact]
    public void Inhaltsgleiches_gesperrtes_Ziel_bleibt_ohne_Fehler()
    {
        var source = Path.Combine(_dir, "quelle.exe");
        var target = Path.Combine(_dir, "ziel.exe");
        File.WriteAllBytes(source, [1, 2, 3]);
        File.WriteAllBytes(target, [1, 2, 3]);
        using var running = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);   // wie eine laufende exe: kein Schreiben
        Assert.False(UpdateHelperCopy.EnsureCopy(source, target));
    }

    [Fact]
    public void Anderer_Inhalt_gleicher_Laenge_wird_ueberschrieben()
    {
        var source = Path.Combine(_dir, "quelle.exe");
        var target = Path.Combine(_dir, "ziel.exe");
        File.WriteAllBytes(source, [1, 2, 3]);
        File.WriteAllBytes(target, [1, 2, 4]);
        Assert.True(UpdateHelperCopy.EnsureCopy(source, target));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(target));
    }

    [Fact]
    public void Gesperrtes_Ziel_mit_anderem_Inhalt_wirft()
    {
        var source = Path.Combine(_dir, "quelle.exe");
        var target = Path.Combine(_dir, "ziel.exe");
        File.WriteAllBytes(source, [1, 2, 3]);
        File.WriteAllBytes(target, [9]);
        using var running = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Throws<IOException>(() => UpdateHelperCopy.EnsureCopy(source, target));
    }
}
