// ToastModelTests.cs – Modell der Windows-Benachrichtigungen: launch-Argument (ToastLaunch), Ziel (ToastTarget) und
//                      Tags (ToastTags)
// Zweck: launch hin und zurück für main, window, run
//        und agent (Schlüssel URL-kodiert), fremde oder verfälschte Formen streng abgelehnt, Build nur für gültige Ziele,
//        Tags höchstens 64 Zeichen (längere mit den ersten 16 Hexzeichen von SHA-256 des Schlüssels).
//        Ziel task (Fenster „Aufgaben“ beim Lauf, Schlüssel ‹aufgabe›/‹lauf›) hin und zurück,
//        TryGetTaskRun und strenge Ablehnung fremder Schlüssel.
// Stand: 2026-11-17
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Core.Notifications;

namespace ClaudeCockpit.Core.Tests;

public sealed class ToastModelTests
{
    [Fact]
    public void Launch_hin_und_zurück()
    {
        Assert.Equal("cockpit=4711;target=main", ToastLaunch.Build(4711, ToastTarget.Main));
        Assert.Equal("cockpit=4711;target=window", ToastLaunch.Build(4711, ToastTarget.Window));
        Assert.Equal("cockpit=4711;target=run:wf%3Aabc-1_2", ToastLaunch.Build(4711, ToastTarget.Run("wf:abc-1_2")));
        Assert.Equal("cockpit=4711;target=agent:a%3Bb%3Dc%20%C3%BC", ToastLaunch.Build(4711, ToastTarget.Agent("a;b=c ü")));

        ToastTarget[] targets =
        [
            ToastTarget.Main, ToastTarget.Window,
            ToastTarget.Run("wf:abc-1_2"), ToastTarget.Run(new string('k', 80)),
            ToastTarget.Agent("a;b=c ü/%&?#"), ToastTarget.Agent("target=main;cockpit=1"), ToastTarget.Agent("😀"),
            ToastTarget.Agent(new string('ä', 200)),
        ];
        foreach (var target in targets)
        {
            var launch = ToastLaunch.Build(int.MaxValue, target);

            Assert.Equal(2, launch.Split(';').Length);   // Schlüssel mit ; und = bleiben kodiert
            Assert.True(ToastLaunch.TryParse(launch, out var pid, out var back), launch);
            Assert.Equal(int.MaxValue, pid);
            Assert.Equal(target, back);
        }
    }

    [Fact]
    public void Fremdes_Launch_wird_abgelehnt()
    {
        string?[] foreign =
        [
            null, "", "main",
            "target=main",                              // ohne cockpit=
            "cockpit=4711",                             // ohne target=
            "target=main;cockpit=4711",                 // andere Reihenfolge
            "cockpit=4711;target=main;x=1",             // drittes Feld
            "cockpit=4711;target=main;",
            "cockpit=4711;cockpit=4711",
            "Cockpit=4711;target=main",                 // Groß- und Kleinschreibung zählt
            " cockpit=4711;target=main",
            "cockpit=4711;target=main ",
            "cockpit=;target=main",
            "cockpit=0;target=main",
            "cockpit=-1;target=main",
            "cockpit=+1;target=main",
            "cockpit=01;target=main",                   // nur die Form, die Build schreibt
            "cockpit=2147483648;target=main",           // über int.MaxValue
            "cockpit=1e3;target=main",
            "cockpit=" + (char)0x0661 + ";target=main", // arabisch-indische Ziffer
            "cockpit=4711;target=",
            "cockpit=4711;target=other",                // unbekanntes Ziel
            "cockpit=4711;target=Main",
            "cockpit=4711;target=main:x",
            "cockpit=4711;target=window:",
            "cockpit=4711;target=run",
            "cockpit=4711;target=run:",                 // leerer Schlüssel
            "cockpit=4711;target=run:a%3Bb",            // ; ist kein Zeichen eines runKey
            "cockpit=4711;target=run:wf:abc",           // nicht kodiert (Build schreibt %3A)
            "cockpit=4711;target=run:" + new string('k', 81),   // runKey höchstens 80 Zeichen
            "cockpit=4711;target=agent:",
            "cockpit=4711;target=agent:a%0Ab",          // Steuerzeichen
            "cockpit=4711;target=agent:%FF",            // kein UTF-8
            "cockpit=4711;target=agent:a%2",            // abgebrochene Kodierung
            "cockpit=4711;target=agent:a%3bb",          // kleine Hexziffern (Build schreibt groß)
            "cockpit=4711;target=agent:a b",            // Leerzeichen unkodiert
            "cockpit=4711;target=agent:" + string.Concat(Enumerable.Repeat("%C3%A4", 201)),   // 201 Zeichen
            "cockpit=4711;target=agent:" + new string('x', 5000),
        ];
        foreach (var launch in foreign)
        {
            Assert.False(ToastLaunch.TryParse(launch!, out var pid, out var target), launch);
            Assert.Equal(0, pid);
            Assert.Null(target);
        }
    }

    [Fact]
    public void Build_nur_für_gültige_Ziele()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ToastLaunch.Build(0, ToastTarget.Main));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToastLaunch.Build(-1, ToastTarget.Main));
        Assert.Throws<ArgumentNullException>(() => ToastLaunch.Build(1, null!));

        ToastTarget[] invalid =
        [
            new("other", null), new("main", "x"), new("window", "x"), new("run", null), new("run", ""),
            ToastTarget.Run("a;b"), ToastTarget.Run(new string('k', 81)), new("agent", null), ToastTarget.Agent(""),
            ToastTarget.Agent("a\nb"), ToastTarget.Agent(new string('x', 201)),
            ToastTarget.Agent("a" + (char)0xD800 + "b"),   // einsames Ersatzzeichen: käme nicht unverändert zurück
        ];
        foreach (var target in invalid)
        {
            Assert.False(target.IsValid, target.ToString());
            Assert.Throws<ArgumentException>(() => ToastLaunch.Build(1, target));
        }
        Assert.True(ToastTarget.Agent("😀").IsValid);
    }

    [Fact]   // Fenster „Aufgaben“ beim Lauf, Schlüssel ‹aufgabe›/‹lauf›
    public void Ziel_task_hin_und_zurueck()
    {
        var target = ToastTarget.TaskRun("0000000a", "20261117-080000");
        Assert.Equal(new ToastTarget("task", "0000000a/20261117-080000"), target);
        Assert.True(target.IsValid);
        Assert.Equal("cockpit=4711;target=task:0000000a%2F20261117-080000", ToastLaunch.Build(4711, target));

        foreach (var t in new[] { target, ToastTarget.TaskRun("ffffffff", "20261117-080000-12") })
        {
            Assert.True(ToastLaunch.TryParse(ToastLaunch.Build(4711, t), out var pid, out var back));
            Assert.Equal(4711, pid);
            Assert.Equal(t, back);
            Assert.True(back.TryGetTaskRun(out var taskId, out var runId));
            Assert.Equal(t.Key, $"{taskId}/{runId}");
        }
        Assert.Equal("task-0000000a/20261117-080000", ToastTags.For(ToastTags.TaskPrefix, target.Key));

        // ungültige Schlüssel: Kennung nach AutoTask.IsValidId, Lauf nach AutoTaskRunFolders.IsRunId
        ToastTarget[] invalid =
        [
            new("task", null), new("task", ""), new("task", "0000000a"), new("task", "0000000a/"),
            new("task", "/20261117-080000"), new("task", "0000000A/20261117-080000"), new("task", "0000000/20261117-080000"),
            new("task", "../x/20261117-080000"), new("task", "0000000a/20261117-080000/x"), new("task", "0000000a/20261117-0800"),
            new("task", "0000000a/20261131-080000"), new("task", "0000000a/20261117-080000-1"), new("task", "0000000a\\20261117-080000"),
            ToastTarget.TaskRun("0000000a", "..\\..\\x"),
        ];
        foreach (var t in invalid)
        {
            Assert.False(t.IsValid, t.ToString());
            Assert.False(t.TryGetTaskRun(out var taskId, out var runId));
            Assert.Null(taskId);
            Assert.Null(runId);
            Assert.Throws<ArgumentException>(() => ToastLaunch.Build(1, t));
        }
        Assert.False(ToastTarget.Main.TryGetTaskRun(out _, out _));
        Assert.False(ToastTarget.Run("0000000a/20261117-080000").TryGetTaskRun(out _, out _));   // andere Art
        Assert.Throws<ArgumentNullException>(() => ToastTarget.TaskRun(null!, "20261117-080000"));
        Assert.Throws<ArgumentNullException>(() => ToastTarget.TaskRun("0000000a", null!));

        string[] foreign =
        [
            "cockpit=4711;target=task",
            "cockpit=4711;target=task:",
            "cockpit=4711;target=task:0000000a/20261117-080000",      // nicht kodiert (Build schreibt %2F)
            "cockpit=4711;target=task:0000000a%2f20261117-080000",    // kleine Hexziffern
            "cockpit=4711;target=task:0000000a%2F20261117",
            "cockpit=4711;target=task:..%2F20261117-080000",
            "cockpit=4711;target=Task:0000000a%2F20261117-080000",
        ];
        foreach (var launch in foreign)
            Assert.False(ToastLaunch.TryParse(launch, out _, out _), launch);
    }

    [Fact]
    public void Lange_Kennung_ergibt_Tag_höchstens_64()
    {
        Assert.Equal("wait", ToastTags.For(ToastTags.Wait, null));
        Assert.Equal("main-done", ToastTags.For(ToastTags.MainDone, null));
        Assert.Equal("window", ToastTags.For(ToastTags.Window, null));
        Assert.Equal("run-wf:abc-1_2", ToastTags.For(ToastTags.RunPrefix, "wf:abc-1_2"));
        Assert.Equal("agent-a1b2", ToastTags.For(ToastTags.AgentPrefix, "a1b2"));

        var fits = new string('k', 60);   // "run-" + 60 = 64 Zeichen: bleibt wörtlich
        Assert.Equal("run-" + fits, ToastTags.For("run", fits));

        foreach (var key in new[] { new string('k', 61), new string('k', 100), new string('ä', 200) + "😀" })
        {
            var expected = "run-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];

            var tag = ToastTags.For("run", key);

            Assert.Equal(expected, tag);
            Assert.Equal(20, tag.Length);
            Assert.Equal(tag, ToastTags.For("run", key));   // gleicher Schlüssel, gleicher Tag
        }
        Assert.NotEqual(ToastTags.For("run", new string('k', 100)), ToastTags.For("run", new string('k', 101)));
        Assert.Equal(22, ToastTags.For("agent", new string('a', 200)).Length);

        Assert.Throws<ArgumentNullException>(() => ToastTags.For(null!, "x"));
        Assert.Throws<ArgumentException>(() => ToastTags.For("", "x"));
        Assert.Throws<ArgumentException>(() => ToastTags.For(new string('p', 48), null));   // Präfix + "-" + 16 Hex > 64
    }
}
