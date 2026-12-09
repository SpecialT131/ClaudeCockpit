// ClaudeProgramFileTests.cs – Prüfung der Programmdatei von Claude vor jedem Start (Fix-Branch „Claude-Platzhalter beim
//                             Selbst-Update“): Platzhalter des npm-Pakets erkennen, echte Programme nie aufhalten
// Stand: 2026-12-04
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Launch;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Core.Tests;

public sealed class ClaudeProgramFileTests : IDisposable
{
    // Anfang des Platzhalters bin/claude.exe aus @anthropic-ai/claude-code 2.1.335.
    private const string StubText = "echo \"Error: claude native binary not installed.\" >&2\necho \"\" >&2\n";

    private readonly TempDir _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private string WriteFile(string name, byte[] content)
    {
        var path = _tmp.Combine(name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private string Stub() => WriteFile("claude.exe", Encoding.ASCII.GetBytes(StubText));

    [Fact]
    public void Kopf_mit_MZ_ist_ein_Programm()
    {
        Assert.Equal(ClaudeProgramState.Program, ClaudeProgramFile.Classify("MZ\x90\0"u8));
        Assert.Equal(ClaudeProgramState.Program, ClaudeProgramFile.Classify("MZ"u8));
    }

    [Fact]
    public void Shell_Text_leere_und_zu_kurze_Datei_sind_kein_Programm()
    {
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Classify(Encoding.ASCII.GetBytes(StubText)));
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Classify([]));
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Classify("M"u8));
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Classify("ZM"u8));
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Classify("mz"u8));
    }

    [Fact]
    public void Platzhalter_auf_der_Platte_ist_kein_Programm()
    {
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Inspect(Stub()));
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Inspect(WriteFile("leer.exe", [])));
    }

    [Fact]
    public void Echtes_Programm_auf_der_Platte_ist_ein_Programm()
    {
        // Das laufende Programm (testhost bzw. dotnet) ist eine echte PE-Datei.
        Assert.Equal(ClaudeProgramState.Program, ClaudeProgramFile.Inspect(Environment.ProcessPath!));
        Assert.Equal(ClaudeProgramState.Program, ClaudeProgramFile.Inspect(WriteFile("mz.exe", [(byte)'M', (byte)'Z', 0x90, 0, 3])));
    }

    [Fact]
    public void Fehlende_Datei_ist_Missing_Ordner_und_gesperrte_Datei_sind_Unknown()
    {
        // Missing: Läufe warten begrenzt; Unknown = starten wie bisher, den Fehler meldet dann CreateProcess selbst.
        Assert.Equal(ClaudeProgramState.Missing, ClaudeProgramFile.Inspect(_tmp.Combine("fehlt", "claude.exe")));   // Ordner fehlt
        Assert.Equal(ClaudeProgramState.Missing, ClaudeProgramFile.Inspect(_tmp.Combine("nicht-da.exe")));        // Datei fehlt
        Assert.Equal(ClaudeProgramState.Unknown, ClaudeProgramFile.Inspect(_tmp.Root));
        Assert.Equal(ClaudeProgramState.Unknown, ClaudeProgramFile.Inspect(""));

        var locked = Stub();
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(ClaudeProgramState.Unknown, ClaudeProgramFile.Inspect(locked));
    }

    [Fact]
    public void Prüfung_lässt_Ersetzen_und_Löschen_durch_npm_zu()
    {
        // npm (install.cjs) löscht den Platzhalter und legt einen harten Link an: Die Prüfung darf danach nichts offen halten.
        var stub = Stub();
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Inspect(stub));
        File.Delete(stub);
        File.WriteAllBytes(stub, [(byte)'M', (byte)'Z']);
        Assert.Equal(ClaudeProgramState.Program, ClaudeProgramFile.Inspect(stub));
    }

    [Fact]
    public void Prüfung_teilt_Löschen_mit_einem_Halter_der_löschen_darf()
    {
        // npm löscht den Platzhalter (unlinkSync): Ein Halter mit DELETE-Zugriff sperrt jeden Leser ohne FileShare.Delete aus.
        var stub = Stub();
        using var holder = CreateFileW(stub, GenericRead | Delete, ShareAll, 0, OpenExisting, 0, 0);
        Assert.False(holder.IsInvalid, $"CreateFileW: {Marshal.GetLastWin32Error()}");
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Inspect(stub));
    }

    private const uint GenericRead = 0x80000000, Delete = 0x00010000, ShareAll = 7, OpenExisting = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition,
                                                     uint flags, nint template);

    [Fact]
    public void Prüfung_liest_auch_eine_Datei_die_gerade_geschrieben_wird()
    {
        // Ein Schreiber, der Lesen und Löschen teilt, sperrt die Prüfung nicht aus.
        var stub = Stub();
        using var writer = new FileStream(stub, FileMode.Open, FileAccess.Write, FileShare.Read | FileShare.Delete);
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.Inspect(stub));
    }

    [Fact]
    public void EnsureStartable_wirft_nur_beim_Platzhalter_mit_dem_Text_für_das_Terminal()
    {
        var error = Assert.Throws<ClaudeProgramNotReadyException>(() => ClaudeProgramFile.EnsureStartable(Stub()));
        Assert.Equal(ClaudeProgramFile.SessionText, error.Message);
        Assert.Contains("„Neu starten“", ClaudeProgramFile.SessionText);

        ClaudeProgramFile.EnsureStartable(Environment.ProcessPath!);              // Programm: kein Fehler
        ClaudeProgramFile.EnsureStartable(_tmp.Combine("fehlt", "claude.exe"));   // Missing: CreateProcess meldet selbst
    }

    [Fact]
    public void TaskState_nennt_alle_Zustände_nur_für_das_gefundene_Claude()
    {
        var stub = Stub();
        Assert.Equal(ClaudeProgramState.NotAProgram, ClaudeProgramFile.TaskState(new ClaudeLaunch(stub, null, "PATH (npm, claude.exe)"), null));
        Assert.Equal(ClaudeProgramState.Program,
                     ClaudeProgramFile.TaskState(new ClaudeLaunch(Environment.ProcessPath!, null, "PATH"), null));
        Assert.Equal(ClaudeProgramState.Missing,
                     ClaudeProgramFile.TaskState(new ClaudeLaunch(_tmp.Combine("fehlt", "claude.exe"), null, "PATH"), null));

        // npm ersetzt den Platzhalter mit unlinkSync und linkSync bzw. copyFileSync: Dazwischen fehlt die Datei (Missing) oder ist
        // gesperrt (Unknown).
        var locked = Stub();
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(ClaudeProgramState.Unknown, ClaudeProgramFile.TaskState(new ClaudeLaunch(locked, null, "PATH"), null));

        // Prüf-Programm (--cockpit-task-claude), Rückfall über cmd.exe, kein Claude: nicht geprüft.
        Assert.Null(ClaudeProgramFile.TaskState(new ClaudeLaunch(stub, null, "PATH"), @"C:\temp\probe.exe"));
        Assert.Null(ClaudeProgramFile.TaskState(new ClaudeLaunch(stub, "x.cmd", "PATH (npm)"), null));   // nur ViaCmd trägt
        Assert.Null(ClaudeProgramFile.TaskState(null, null));
    }

    [Theory]
    [InlineData(ClaudeProgramState.Program, false, 0, false)]
    [InlineData(ClaudeProgramState.Program, true, 0, false)]
    [InlineData(ClaudeProgramState.NotAProgram, false, 0, true)]
    [InlineData(ClaudeProgramState.Missing, false, 0, true)]
    [InlineData(ClaudeProgramState.Missing, false, 599, true)]    // 9:59 min
    [InlineData(ClaudeProgramState.Missing, false, 600, false)]   // 10 min: Grenze erreicht
    [InlineData(ClaudeProgramState.Missing, true, 600, false)]
    [InlineData(ClaudeProgramState.Unknown, false, 0, false)]
    [InlineData(ClaudeProgramState.Unknown, true, 0, true)]
    public void ShouldWait_Tabelle(ClaudeProgramState state, bool waiting, int missingSeconds, bool expected) =>
        Assert.Equal(expected, ClaudeProgramFile.ShouldWait(state, waiting, TimeSpan.FromSeconds(missingSeconds)));

    [Fact]
    public void Grenze_und_Text_der_Wartephase_bei_fehlender_Datei()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), ClaudeProgramFile.MissingWaitLimit);
        Assert.Equal("claude.exe fehlt gerade (vermutlich aktualisiert sich Claude)", ClaudeProgramFile.MissingLogText);
    }
}
