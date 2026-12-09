// StatsArchiveTests.cs – Lage der Ablageorte für die Quellenzeile der Statistik
// Zweck: archive in central-stats bedeutet: mindestens ein Ablageort hat den Ordner sessions oder gepackt;
//        fehlende, leere und ungültige Orte zählen nicht, nichts wirft.
// Stand: 2026-11-24
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsArchiveTests : IDisposable
{
    private readonly TempDir _tmp = new();

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void Ort_mit_sessions_oder_gepackt()
    {
        var leer = _tmp.Combine("leer");
        Directory.CreateDirectory(leer);
        var fehlt = _tmp.Combine("fehlt");
        Assert.False(StatsArchive.Readable([]));
        Assert.False(StatsArchive.Readable([leer, fehlt, "", "relativ\\ort", "ungültig\0"]));

        var sitzungen = _tmp.Combine("a");
        Directory.CreateDirectory(Path.Combine(sitzungen, "sessions"));
        Assert.True(StatsArchive.Readable([leer, sitzungen]));

        var gepackt = _tmp.Combine("b");
        Directory.CreateDirectory(Path.Combine(gepackt, "gepackt"));
        Assert.True(StatsArchive.Readable([gepackt]));

        // eine Datei namens sessions ist kein Ordner
        var datei = _tmp.Combine("c");
        Directory.CreateDirectory(datei);
        File.WriteAllText(Path.Combine(datei, "sessions"), "");
        Assert.False(StatsArchive.Readable([datei]));

        Assert.Throws<ArgumentNullException>(() => StatsArchive.Readable(null!));
    }
}
