// CockpitStatusUpdateFieldsTests.cs – neue Statusfelder claudeArgs, lastInput, promptEmpty
// Zweck: Die Felder stehen nur mit Wert in der Datei (ältere Leser sehen nichts Neues), alte Dateien ohne die Schlüssel
//        bleiben lesbar, der Schnappschuss reicht sie durch (ClaudeArgs nur wenn true), OwnStatus trägt lastInput.
// Stand: 2026-12-17
using System.Text.Json;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Text;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitStatusUpdateFieldsTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static CockpitStatus Bare() => new(
        CockpitStatusKinds.Session, 4711, 1795131913123, 1, null, null, null, null, CockpitStates.Idle, null, null, null,
        null, null, null, null, 0, null, null, Now);

    private static CockpitStatusFacts Facts() => new(
        Pid: 4711, Started: 1795131913123, Hwnd: 1, Cwd: @"C:\proj", SessionId: null, ProjectDir: null, Title: null,
        Main: MainState.Idle, ClaudeEnded: false, Attention: NoAttention, ProgramWaitKind: null, Since: null, Seen: null,
        Session: null, Usage: null, Tracker: Snapshot(), EndHint: null, ClaudePid: 4712, Now: Now);

    [Fact]
    public void Neue_Felder_fehlen_wenn_nicht_gesetzt()
    {
        var json = JsonSerializer.Serialize(Bare(), Json.Web);
        Assert.DoesNotContain("claudeArgs", json);
        Assert.DoesNotContain("lastInput", json);
        Assert.DoesNotContain("promptEmpty", json);

        var set = JsonSerializer.Serialize(Bare() with { ClaudeArgs = true, LastInput = 1234, PromptEmpty = false }, Json.Web);
        Assert.Contains("\"claudeArgs\":true", set);
        Assert.Contains("\"lastInput\":1234", set);
        Assert.Contains("\"promptEmpty\":false", set);
    }

    [Fact]
    public void Alte_Datei_ohne_Felder_bleibt_lesbar()
    {
        var old = Bare();
        File.WriteAllText(Path.Combine(_tmp.Root, CockpitStatusPaths.FileName(old.Pid, old.Started)),
                          JsonSerializer.Serialize(old, Json.Web));

        var read = Assert.Single(CockpitStatusStore.ReadAll(_tmp.Root, (_, _) => true, deleteDead: false));
        Assert.Null(read.ClaudeArgs);
        Assert.Null(read.LastInput);
        Assert.Null(read.PromptEmpty);
    }

    [Fact]
    public void Felder_laufen_durch_die_Datei()
    {
        var status = Bare() with { ClaudeArgs = true, LastInput = 1795131999000, PromptEmpty = true };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(_tmp.Root, status));
        Assert.Equal(status, Assert.Single(CockpitStatusStore.ReadAll(_tmp.Root, (_, _) => true, deleteDead: false)));
    }

    [Fact]
    public void Snapshot_reicht_Felder_durch()
    {
        var plain = CockpitStatusSnapshot.From(Facts());
        Assert.Null(plain.ClaudeArgs);
        Assert.Null(plain.LastInput);
        Assert.Null(plain.PromptEmpty);

        var full = CockpitStatusSnapshot.From(Facts() with { ClaudeArgs = true, LastInput = 99, PromptEmpty = false });
        Assert.True(full.ClaudeArgs);
        Assert.Equal(99, full.LastInput);
        Assert.False(full.PromptEmpty);
    }

    [Fact]
    public void OwnStatus_mit_lastInput()
    {
        Assert.Null(CentralHandoff.OwnStatus(8, 1795131900000, 5, Now).LastInput);
        Assert.Equal(777, CentralHandoff.OwnStatus(8, 1795131900000, 5, Now, lastInput: 777).LastInput);
    }
}
