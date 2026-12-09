// CentralTaskRunsTests.cs – Host→Seite central-task-runs und die Regeln der Liste der Aufgabenläufe in der Zentrale
// Stand: 2026-11-28
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public class CentralTaskRunsTests
{
    private static AutoTaskSessionEntry Entry(string session, DateTimeOffset started, string run = "20261127-020000", string folder = @"C:\Projekte\A") =>
        new(session, "task-1", run, "Nachtbericht", folder, started, null, AutoTaskRunState.Running, 0.5m, true);

    [Fact]
    public void Nachricht_traegt_alle_Felder()
    {
        var sid = "01234567-89ab-cdef-0123-456789abcdef";
        var entry = new AutoTaskSessionEntry(sid, "t1", "20261127-020000", "Nachtbericht", @"C:\Projekte\A",
            new DateTimeOffset(2026, 11, 27, 1, 0, 0, TimeSpan.Zero), null, AutoTaskRunState.Running, 0.5m, true);

        var json = HostMessages.CentralTaskRuns([entry], unreadable: false);

        Assert.Equal(
            "{\"type\":\"central-task-runs\",\"runs\":[{\"sessionId\":\"" + sid + "\",\"taskId\":\"t1\",\"runId\":\"20261127-020000\"," +
            "\"name\":\"Nachtbericht\",\"folder\":\"C:\\\\Projekte\\\\A\",\"started\":\"2026-11-27T01:00:00Z\",\"ended\":null," +
            "\"state\":\"running\",\"costUsd\":0.5,\"seen\":true}],\"error\":null}", json);
    }

    [Fact]
    public void Nachricht_unlesbar_traegt_error()
    {
        var json = HostMessages.CentralTaskRuns([], unreadable: true);
        Assert.Contains("\"error\":\"unreadable\"", json);
        Assert.Contains("\"runs\":[]", json);
    }

    [Fact]
    public void Newest_schickt_hoechstens_die_neuesten()
    {
        var t0 = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var runs = Enumerable.Range(0, 7).Select(i => Entry("01234567-89ab-cdef-0123-45678900000" + i, t0.AddDays(i), "r" + i)).ToList();

        var newest = CentralTaskRuns.Newest(runs, 5);

        Assert.Equal(["r6", "r5", "r4", "r3", "r2"], newest.Select(r => r.RunId).ToArray());
    }

    [Fact]
    public void Folders_ist_gross_klein_egal()
    {
        var sid = "ABCDEF01-89AB-CDEF-0123-456789ABCDEF";
        var folders = CentralTaskRuns.Folders([Entry(sid, DateTimeOffset.UtcNow)]);

        Assert.Equal(@"C:\Projekte\A", folders[sid.ToLowerInvariant()]);
    }

    [Fact]
    public void HasFolder_kennt_den_Ordner_eines_Laufs_normalisiert_und_gross_klein_egal()
    {
        var folders = CentralTaskRuns.Folders([Entry("01234567-89ab-cdef-0123-456789abcdef", DateTimeOffset.UtcNow, folder: @"C:\Projekte\Ä\")]);

        Assert.True(CentralTaskRuns.HasFolder(folders, @"c:\projekte\ä"));
        Assert.False(CentralTaskRuns.HasFolder(folders, @"C:\Projekte\B"));
        Assert.False(CentralTaskRuns.HasFolder(folders, "relativ"));
    }

    [Fact]
    public void FolderOf_fuer_eine_Sitzung_faellt_auf_den_Ordner_des_Laufs_zurueck()
    {
        var sid = "01234567-89ab-cdef-0123-456789abcdef";
        var folders = CentralTaskRuns.Folders([Entry(sid, DateTimeOffset.UtcNow)]);

        var folder = CentralFilesRules.FolderOf(CentralScopes.Session, sid, id => null ?? (folders.TryGetValue(id, out var f) ? f : null), _ => false);

        Assert.Equal(@"C:\Projekte\A", folder);
    }
}
