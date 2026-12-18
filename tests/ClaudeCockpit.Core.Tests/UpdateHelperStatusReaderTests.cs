// UpdateHelperStatusReaderTests.cs – Tests für den reflexionsfreien Statusdatei-Leser des Hilfsprogramms
// Stand: 2026-12-17
using System.Text;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateHelperStatusReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-hsr-" + Guid.NewGuid().ToString("N"));

    public UpdateHelperStatusReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string Put(int pid, long started, string json, bool bom = false)
    {
        var path = Path.Combine(_dir, CockpitStatusPaths.FileName(pid, started));
        var body = Encoding.UTF8.GetBytes(json);
        File.WriteAllBytes(path, bom ? [0xEF, 0xBB, 0xBF, .. body] : body);
        return path;
    }

    private static bool Alive(int pid, long started) => pid != 99;

    private IReadOnlyList<UpdateHelperWindow> Read() => UpdateHelperStatusReader.ReadLiving(_dir, Alive);

    [Fact]
    public void Gueltige_Datei_wird_gelesen()
    {
        Put(5, 1000, """{"kind":"session","state":"idle","pid":5,"started":1000,"hwnd":4660}""");
        var w = Assert.Single(Read());
        Assert.Equal(new UpdateHelperWindow(5, 1000, 4660, false), w);
    }

    [Fact]
    public void Art_central_wird_erkannt()
    {
        Put(5, 1000, """{"kind":"central","state":"idle","pid":5,"started":1000,"hwnd":7}""");
        Assert.True(Assert.Single(Read()).Central);
    }

    [Fact]
    public void BOM_wird_ueberlesen()
    {
        Put(5, 1000, """{"kind":"session","state":"idle","pid":5,"started":1000,"hwnd":7}""", bom: true);
        Assert.Single(Read());
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    [InlineData("""{"kind":5,"state":"idle","pid":5,"started":1000,"hwnd":7}""")]
    [InlineData("""{"state":"idle","pid":5,"started":1000,"hwnd":7}""")]
    [InlineData("""{"kind":"session","pid":5,"started":1000,"hwnd":7}""")]
    [InlineData("""{"kind":"session","state":"idle","pid":"5","started":1000,"hwnd":7}""")]
    [InlineData("""{"kind":"session","state":"idle","pid":5,"started":1000,"hwnd":"x"}""")]
    public void Kaputtes_oder_fremdes_JSON_wird_uebergangen_ohne_Wurf(string json)
    {
        var path = Put(5, 1000, json);
        Assert.Empty(Read());
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Pid_oder_Started_ungleich_Dateiname_wird_uebergangen()
    {
        Put(5, 1000, """{"kind":"session","state":"idle","pid":6,"started":1000,"hwnd":7}""");
        Put(7, 2000, """{"kind":"session","state":"idle","pid":7,"started":2001,"hwnd":7}""");
        Assert.Empty(Read());
    }

    [Fact]
    public void Zu_grosse_Datei_wird_uebergangen()
    {
        Put(5, 1000, """{"kind":"session","state":"idle","pid":5,"started":1000,"hwnd":7,"title":" """
            + new string('x', CockpitStatusStore.MaxBytes) + """ "}""");
        Assert.Empty(Read());
    }

    [Fact]
    public void Hwnd_fehlt_oder_0_ergibt_Fenster_ohne_Handle()
    {
        Put(5, 1000, """{"kind":"session","state":"idle","pid":5,"started":1000}""");
        Put(6, 1001, """{"kind":"session","state":"idle","pid":6,"started":1001,"hwnd":0}""");
        var all = Read();
        Assert.Equal(2, all.Count);
        Assert.All(all, w => Assert.Equal(0, w.Hwnd));
    }

    [Fact]
    public void Toter_Prozess_wird_uebergangen_und_nicht_geloescht()
    {
        var path = Put(99, 1000, """{"kind":"session","state":"idle","pid":99,"started":1000,"hwnd":7}""");
        Assert.Empty(Read());
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Fremde_Dateinamen_und_fehlender_Ordner_ergeben_nichts()
    {
        File.WriteAllText(Path.Combine(_dir, "central-quota.json"), "{}");
        Assert.Empty(Read());
        Assert.Empty(UpdateHelperStatusReader.ReadLiving(Path.Combine(_dir, "gibt-es-nicht"), Alive));
    }

    [Fact]
    public void Reihenfolge_nach_Started_dann_Pid()
    {
        Put(8, 3000, """{"kind":"session","state":"idle","pid":8,"started":3000,"hwnd":1}""");
        Put(9, 2000, """{"kind":"session","state":"idle","pid":9,"started":2000,"hwnd":1}""");
        Assert.Equal([9, 8], Read().Select(w => w.Pid));
    }
}
