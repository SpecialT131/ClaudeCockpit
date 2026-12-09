// GuideStoreTests.cs – Lesen und Schreiben von guide.json unter Mutex
// Stand: 2026-12-04
using ClaudeCockpit.Core.Guide;

namespace ClaudeCockpit.Core.Tests;

public sealed class GuideStoreTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);
    private static readonly DateTime Start = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    private static string Config(TempDir dir, DateTime created)
    {
        var p = dir.Combine("config.json");
        File.WriteAllText(p, "{}");
        File.SetCreationTimeUtc(p, created);
        return p;
    }

    [Fact]
    public void Update_legt_an_und_entscheidet_einmal()
    {
        using var dir = new TempDir();
        var guide = dir.Combine("l", "guide.json");
        var config = Config(dir, Start.AddMinutes(-5));
        var r = GuideStore.Update(guide, config, Start, s => s);
        Assert.Null(r.Error);
        Assert.True(r.Created);
        Assert.False(r.Recovered);
        Assert.Equal(GuideInstall.Existing, r.State!.Install);
        Assert.True(File.Exists(guide));

        File.Delete(config);
        Config(dir, Start.AddMinutes(1));   // jünger als der Prozess
        var r2 = GuideStore.Update(guide, config, Start, s => s);
        Assert.False(r2.Created);
        Assert.Equal(GuideInstall.Existing, r2.State!.Install);

        var other = dir.Combine("o", "guide.json");   // ohne config.json
        var r3 = GuideStore.Update(other, dir.Combine("fehlt.json"), Start, s => s);
        Assert.Equal(GuideInstall.New, r3.State!.Install);
        Assert.True(r3.Created);
    }

private static string Window(TempDir dir, DateTime written, params string[] sub)
    {
        var p = dir.Combine([.. sub, "window.json"]);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "{}");
        File.SetLastWriteTimeUtc(p, written);
        return p;
    }

    [Fact]
    public void Update_Bestand_nur_durch_window_json_Ruling_R_EA_2()
    {
        using var dir = new TempDir();
        var guide = dir.Combine("l", "guide.json");
        var config = Config(dir, Start.AddMinutes(1));   // config.json jünger als der Prozess (ConfigStore ersetzt die Datei)
        Window(dir, Start.AddDays(-2), "l");              // window.json im Ordner von guide.json, vor dem Start geschrieben
        var r = GuideStore.Update(guide, config, Start, s => s);
        Assert.Null(r.Error);
        Assert.Equal(GuideInstall.Existing, r.State!.Install);
    }

    [Fact]
    public void Update_neu_wenn_beide_fehlen_oder_beide_nach_dem_Start_entstanden()
    {
        using var dir = new TempDir();
        var none = GuideStore.Update(dir.Combine("a", "guide.json"), dir.Combine("fehlt.json"), Start, s => s);
        Assert.Equal(GuideInstall.New, none.State!.Install);

        var config = Config(dir, Start.AddMinutes(1));
        Window(dir, Start.AddMinutes(2), "b");
        var late = GuideStore.Update(dir.Combine("b", "guide.json"), config, Start, s => s);
        Assert.Equal(GuideInstall.New, late.State!.Install);

        // eine window.json in einem anderen Ordner zählt nicht
        Window(dir, Start.AddDays(-2), "elsewhere");
        var other = GuideStore.Update(dir.Combine("c", "guide.json"), config, Start, s => s);
        Assert.Equal(GuideInstall.New, other.State!.Install);
    }

    [Fact]
    public void Update_unlesbar_wird_neu_angelegt_ohne_Ausnahme()
    {
        using var dir = new TempDir();
        var guide = dir.Combine("guide.json");
        File.WriteAllText(guide, "{{");
        var r = GuideStore.Update(guide, dir.Combine("config.json"), Start, s => s);
        Assert.Null(r.Error);
        Assert.True(r.Recovered);
        Assert.False(r.Created);
        Assert.NotNull(r.State);
        Assert.NotNull(GuideState.FromJson(File.ReadAllText(guide)));
    }

    [Fact]
    public void Update_lesbare_fremde_Datei_bleibt_ohne_Aenderung_unberuehrt()
    {
        using var dir = new TempDir();
        var guide = dir.Combine("guide.json");
        const string text = """{"version":9,"install":"existing","future":1,"seen":{"x":{"v":1}}}""";
        File.WriteAllText(guide, text);
        var r = GuideStore.Update(guide, dir.Combine("config.json"), Start, s => s);
        Assert.False(r.Recovered);
        Assert.Equal(text, File.ReadAllText(guide));
    }

    [Fact]
    public void Update_schreibt_atomar_und_nur_bei_Aenderung()
    {
        using var dir = new TempDir();
        var guide = dir.Combine("guide.json");
        var config = dir.Combine("config.json");
        GuideStore.Update(guide, config, Start, s => s);
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(guide, old);

        GuideStore.Update(guide, config, Start, s => s);
        Assert.Equal(old, File.GetLastWriteTimeUtc(guide));

        var r = GuideStore.Update(guide, config, Start, s => GuideRules.MarkSeen(s, [new("central.projects", 1)], Today));
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(guide));
        Assert.True(GuideRules.IsSeen(r.State!, "central.projects", 1));
        Assert.True(GuideRules.IsSeen(GuideState.FromJson(File.ReadAllText(guide))!, "central.projects", 1));
        Assert.Empty(Directory.GetFiles(dir.Root, "*.tmp"));
    }

    [Fact]
    public void Update_wartet_auf_den_Mutex_und_meldet_Fehler()
    {
        using var dir = new TempDir();
        var guide = dir.Combine("guide.json");
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var m = new Mutex(false, GuideStore.MutexName);
            m.WaitOne();
            held.Set();
            release.Wait();
            m.ReleaseMutex();
        });
        holder.Start();
        try
        {
            Assert.True(held.Wait(5000));
            var r = GuideStore.Update(guide, dir.Combine("config.json"), Start, s => s, TimeSpan.FromMilliseconds(100));
            Assert.NotNull(r.Error);
            Assert.Null(r.State);
            Assert.False(File.Exists(guide));
        }
        finally
        {
            release.Set();
            holder.Join();
        }
    }

    [Fact]
    public void Update_parallel_eine_Entscheidung_und_beide_Eintraege()
    {
        using var dir = new TempDir();
        var guide = dir.Combine("guide.json");
        var config = Config(dir, Start.AddMinutes(-5));
        using var barrier = new Barrier(2);
        var results = new GuideResult[2];
        var ids = new[] { "central.projects", "cockpit.terminal" };
        var threads = Enumerable.Range(0, 2).Select(i => new Thread(() =>
        {
            barrier.SignalAndWait();
            results[i] = GuideStore.Update(guide, config, Start, s => GuideRules.MarkSeen(s, [new(ids[i], 1)], Today));
        })).ToArray();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();

        Assert.All(results, r => Assert.Null(r.Error));
        Assert.Equal(1, results.Count(r => r.Created));
        var final = GuideState.FromJson(File.ReadAllText(guide))!;
        Assert.Equal(GuideInstall.Existing, final.Install);
        Assert.True(GuideRules.IsSeen(final, ids[0], 1));
        Assert.True(GuideRules.IsSeen(final, ids[1], 1));
    }
}
