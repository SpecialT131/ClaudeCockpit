// AgentWindowRegistryTests.cs – Registry der laufenden Cockpits (AgentWindowRegistry.Update, Remove, IsAlive)
// Zweck: Datei agent-windows.json in einem Temp-Ordner anlegen,
//        eigenen Eintrag ersetzen, tote Einträge (beendet oder andere Startzeit) entfernen, nur den eigenen entfernen,
//        kaputte Datei als leer lesen, besetzter Mutex (null, nichts geschrieben, keine Ausnahme), verlassener Mutex
//        (erworben), Prüfung eines laufenden Prozesses über Nummer und Startzeit. Die Tests nehmen den echten benannten
//        Mutex Local\ClaudeCockpit.AgentWindows, aber nie die echte Datei unter %LOCALAPPDATA%.
// Stand: 2026-11-02
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentWindowRegistryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly PixelRect P = new(0, 0, 1920, 1080);
    private static readonly PixelRect S = new(1920, 0, 3840, 1080);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static CockpitEntry Entry(int pid, int minutes, PixelRect? auto = null) => new(pid, T0.AddMinutes(minutes), P, auto);

    private static bool AllAlive(int pid, DateTimeOffset started) => true;

    /// <summary>Einträge, wie sie in der Datei stehen (ohne die Registry zu benutzen).</summary>
    private static List<CockpitEntry>? Read(string path) =>
        JsonSerializer.Deserialize<List<CockpitEntry>>(File.ReadAllText(path), Json.Web);

    private static string[] TmpFiles(TempDir dir) =>
        Directory.GetFiles(dir.Root, "*.tmp", SearchOption.AllDirectories);

    [Fact]
    public void Update_legt_an_und_liefert_alle()
    {
        using var dir = new TempDir();
        var path = dir.Combine("ClaudeCockpit", "agent-windows.json");   // Ordner fehlt noch
        var a = Entry(200, 5);
        Assert.Equal([a], AgentWindowRegistry.Update(path, a, AllAlive, Wait));
        // Format: Liste, camelCase wie Json.Web, autoScreen null ausgeschrieben.
        Assert.Equal("""[{"pid":200,"started":"2026-11-02T10:05:00+00:00","mainScreen":{"left":0,"top":0,"right":1920,"bottom":1080},"autoScreen":null}]""",
                     File.ReadAllText(path));

        // Zweites Cockpit (früher gestartet): beide, nach Started geordnet.
        var b = Entry(300, 0, S);
        Assert.Equal([b, a], AgentWindowRegistry.Update(path, b, AllAlive, Wait));
        // Der eigene Eintrag wird ersetzt, nicht verdoppelt.
        var a2 = a with { AutoScreen = S };
        Assert.Equal([b, a2], AgentWindowRegistry.Update(path, a2, AllAlive, Wait));
        // Gleiche Startzeit: kleinere Prozessnummer zuerst.
        var c = Entry(100, 0);
        Assert.Equal([c, b, a2], AgentWindowRegistry.Update(path, c, AllAlive, Wait));
        Assert.Equal([c, b, a2], Read(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Tote_Einträge_fallen_weg()
    {
        using var dir = new TempDir();
        var path = dir.Combine("agent-windows.json");
        var a = Entry(200, 0);
        var b = Entry(300, 1);
        var c = Entry(400, 2, S);
        foreach (var e in new[] { a, b, c }) AgentWindowRegistry.Update(path, e, AllAlive, Wait);

        // 200 ist beendet; die Nummer 300 gehört jetzt einem anderen Prozess (andere Startzeit); 400 läuft.
        var running = new Dictionary<int, DateTimeOffset> { [300] = b.Started.AddHours(1), [400] = c.Started };
        var asked = new List<int>();
        bool IsAlive(int pid, DateTimeOffset started)
        {
            asked.Add(pid);
            return running.TryGetValue(pid, out var s) && s == started;
        }

        var own = Entry(500, 3);
        Assert.Equal([c, own], AgentWindowRegistry.Update(path, own, IsAlive, Wait));
        Assert.Equal([c, own], Read(path));
        Assert.Equal([200, 300, 400], asked.Order());
        // Der eigene alte Eintrag wird ersetzt, ohne nach ihm zu fragen.
        asked.Clear();
        Assert.Equal([c, own], AgentWindowRegistry.Update(path, own, IsAlive, Wait));
        Assert.Equal([400], asked);
    }

    [Fact]
    public void Remove_entfernt_nur_den_eigenen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("agent-windows.json");
        var a = Entry(200, 0, S);
        var b = Entry(300, 1);
        AgentWindowRegistry.Update(path, a, AllAlive, Wait);
        AgentWindowRegistry.Update(path, b, AllAlive, Wait);

        AgentWindowRegistry.Remove(path, 200, Wait);
        Assert.Equal([b], Read(path));
        // Unbekannte Nummer: Datei bleibt byte-genau.
        var before = File.ReadAllBytes(path);
        AgentWindowRegistry.Remove(path, 999, Wait);
        Assert.Equal(before, File.ReadAllBytes(path));
        // Der letzte geht: leere Liste.
        AgentWindowRegistry.Remove(path, 300, Wait);
        Assert.Equal("[]", File.ReadAllText(path));
        // Fehlende Datei: nichts, keine Ausnahme, keine neue Datei.
        var missing = dir.Combine("fehlt", "agent-windows.json");
        AgentWindowRegistry.Remove(missing, 200, Wait);
        Assert.False(File.Exists(missing));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Kaputte_Datei_gilt_als_leer()
    {
        using var dir = new TempDir();
        var path = dir.Combine("agent-windows.json");
        var own = Entry(500, 3);
        string[] broken = ["", "kein JSON", "null", "42", "{\"pid\":200}", "[{\"pid\":200", "[1,2]"];
        foreach (var text in broken)
        {
            File.WriteAllText(path, text);
            Assert.Equal([own], AgentWindowRegistry.Update(path, own, AllAlive, Wait));
            Assert.Equal([own], Read(path));
        }
        // Ungültiges UTF-8 außerhalb und innerhalb einer Zeichenkette.
        foreach (var bytes in new byte[][] { [0x5B, 0xFF, 0x5D], Encoding.UTF8.GetBytes("""[{"pid":200,"started":"X"}]""").Select(x => x == (byte)'X' ? (byte)0xFF : x).ToArray() })
        {
            File.WriteAllBytes(path, bytes);
            Assert.Equal([own], AgentWindowRegistry.Update(path, own, AllAlive, Wait));
        }

        // Einzelne kaputte Einträge fallen weg, gültige bleiben; eine BOM schadet nicht.
        var good = Entry(300, 0, S);
        var goodJson = JsonSerializer.Serialize(good, Json.Web);
        File.WriteAllText(path, "\uFEFF[" + goodJson + """
            ,null,{"pid":"x"},{"pid":0,"started":"2026-11-02T10:00:00+00:00"},{"pid":401},
            {"pid":402,"started":"\ud800"},{"pid":403,"started":"2026-11-02T10:00:00+00:00","mainScreen":7}]
            """, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Assert.Equal([good, own], AgentWindowRegistry.Update(path, own, AllAlive, Wait));
        Assert.Equal([good, own], Read(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Besetzter_Mutex_liefert_null()
    {
        using var dir = new TempDir();
        var path = dir.Combine("agent-windows.json");
        AgentWindowRegistry.Update(path, Entry(200, 0), AllAlive, Wait);
        var before = File.ReadAllBytes(path);

        using var held = new Mutex(false, AgentWindowRegistry.MutexName);
        Assert.True(held.WaitOne(Wait));
        try
        {
            // Eigener Thread: Der Mutex gehört diesem Thread, der ihn sonst erneut bekäme.
            IReadOnlyList<CockpitEntry>? result = [];
            Exception? error = null;
            var other = new Thread(() =>
            {
                try
                {
                    result = AgentWindowRegistry.Update(path, Entry(300, 1), AllAlive, TimeSpan.FromMilliseconds(50));
                    AgentWindowRegistry.Remove(path, 200, TimeSpan.FromMilliseconds(50));
                }
                catch (Exception e)
                {
                    error = e;
                }
            });
            other.Start();
            other.Join();
            Assert.Null(error);
            Assert.Null(result);
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            held.ReleaseMutex();
        }
    }

    [Fact]
    public void Verlassener_Mutex_zählt_als_erworben()
    {
        using var dir = new TempDir();
        var path = dir.Combine("agent-windows.json");
        // Ein Thread endet, während er den Mutex hält (wie ein abgestürztes Cockpit): Windows meldet ihn als verlassen.
        var owner = new Thread(() => new Mutex(false, AgentWindowRegistry.MutexName).WaitOne());
        owner.Start();
        owner.Join();
        var a = Entry(200, 0);
        Assert.Equal([a], AgentWindowRegistry.Update(path, a, AllAlive, Wait));
        Assert.Equal([a], AgentWindowRegistry.Update(path, a, AllAlive, Wait));   // danach wieder frei
    }

    [Fact]
    public void IsAlive_prüft_Nummer_und_Startzeit()
    {
        using var self = Process.GetCurrentProcess();
        var started = new DateTimeOffset(self.StartTime.ToUniversalTime(), TimeSpan.Zero);
        Assert.True(AgentWindowRegistry.IsAlive(self.Id, started));
        Assert.True(AgentWindowRegistry.IsAlive(self.Id, started.ToOffset(TimeSpan.FromHours(1))));   // gleicher Zeitpunkt
        Assert.True(AgentWindowRegistry.IsAlive(self.Id, started.AddMilliseconds(900)));             // Toleranz ±1 s
        Assert.True(AgentWindowRegistry.IsAlive(self.Id, started.AddMilliseconds(-900)));
        Assert.False(AgentWindowRegistry.IsAlive(self.Id, started.AddSeconds(5)));                   // Nummer wiederverwendet
        Assert.False(AgentWindowRegistry.IsAlive(self.Id, started.AddSeconds(-5)));
        // Keine Prozessnummer unter Windows: 0, negativ, ungerade (Windows vergibt Vielfache von 4).
        Assert.False(AgentWindowRegistry.IsAlive(0, started));
        Assert.False(AgentWindowRegistry.IsAlive(-4, started));
        Assert.False(AgentWindowRegistry.IsAlive(int.MaxValue, started));
    }

    [Fact]
    public void DefaultPath_liegt_unter_LocalAppData()
    {
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                  "ClaudeCockpit", "agent-windows.json"),
                     AgentWindowRegistry.DefaultPath);
        Assert.Equal(@"Local\ClaudeCockpit.AgentWindows", AgentWindowRegistry.MutexName);
    }
}
