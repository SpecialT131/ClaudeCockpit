// ClaudeProgramFile.cs – prüft vor jedem Start, ob die Programmdatei von Claude ein Windows-Programm ist
// Zweck: Fix-Branch „Claude-Platzhalter beim Selbst-Update“. Das npm-Paket @anthropic-ai/claude-code liefert
//        bin/claude.exe als Platzhalter (500 Byte Shell-Text, kein PE), den erst sein postinstall (install.cjs) durch die
//        native Datei ersetzt. Startet das Cockpit in dieser Lücke – während Claudes Selbst-Update über npm –, zeigt Windows
//        die Meldung „Nicht unterstützte 16-Bit-Anwendung“, CreateProcess wartet bis „OK“ und scheitert dann mit Win32-Fehler
//        216.
// Stand: 2026-12-05
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Launch;

/// <summary>Ergebnis von <see cref="ClaudeProgramFile.Inspect"/>.</summary>
public enum ClaudeProgramState
{
    /// <summary>Die Datei beginnt mit „MZ“: starten.</summary>
    Program,

    /// <summary>Die Datei ist lesbar, aber kein Windows-Programm (Platzhalter des npm-Pakets): nicht starten.</summary>
    NotAProgram,

    /// <summary>Nicht lesbar (gesperrt, Ordner statt Datei, Pfad leer oder ungültig): starten wie bisher, CreateProcess meldet den
    /// Fehler; in einer laufenden Wartephase warten die Läufe weiter. Eine fehlende Datei ist <see cref="Missing"/>.</summary>
    Unknown,

    /// <summary>Datei oder Ordner fehlt (npm löscht den Platzhalter vor dem Anlegen der nativen Datei, oder Claude ist
    /// weg): Läufe warten höchstens <see cref="ClaudeProgramFile.MissingWaitLimit"/>.</summary>
    Missing,
}

/// <summary>Die Programmdatei von Claude ist gerade kein Windows-Programm (Kopf von <see cref="ClaudeProgramFile"/>).</summary>
public sealed class ClaudeProgramNotReadyException(string message) : Exception(message);

/// <summary>Prüfung der Programmdatei von Claude vor jedem Start (Regeln im Kopf der Datei).</summary>
public static class ClaudeProgramFile
{
    /// <summary>Grund im banner „error“ der Sitzung; die Sitzungssteuerung hängt Programm und Arbeitsordner an.</summary>
    public static string SessionText => CockpitTexts.Current.ClaudeUpdating;

    /// <summary>Grund fürs Protokoll (ohne Pfad).</summary>
    public const string LogText = "claude.exe ist kein Windows-Programm, Claude Code wird vermutlich gerade aktualisiert";   // de: Protokoll

    /// <summary>Längste Wartezeit der Läufe bei fehlender Datei (ab dem ersten „fehlt“); danach starten sie wie bisher.</summary>
    public static readonly TimeSpan MissingWaitLimit = TimeSpan.FromMinutes(10);

    /// <summary>Grund fürs Protokoll, wenn die Datei fehlt (ohne Pfad).</summary>
    public const string MissingLogText = "claude.exe fehlt gerade (vermutlich aktualisiert sich Claude)";   // de: Protokoll

    /// <summary>Programm genau dann, wenn <paramref name="head"/> mit „MZ“ beginnt (Kopf).</summary>
    public static ClaudeProgramState Classify(ReadOnlySpan<byte> head) =>
        head.Length >= 2 && head[0] == (byte)'M' && head[1] == (byte)'Z'
            ? ClaudeProgramState.Program
            : ClaudeProgramState.NotAProgram;

    /// <summary>Liest die ersten zwei Byte von <paramref name="path"/> (Kopf); wirft nie.</summary>
    public static ClaudeProgramState Inspect(string? path)
    {
        if (string.IsNullOrEmpty(path)) return ClaudeProgramState.Unknown;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                                            FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.None);
            Span<byte> head = stackalloc byte[2];
            var read = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return Classify(head[..read]);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return ClaudeProgramState.Missing;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return ClaudeProgramState.Unknown;
        }
    }

    /// <summary>Wirft <see cref="ClaudeProgramNotReadyException"/> mit <see cref="SessionText"/>, wenn
    /// <paramref name="executable"/> kein Programm ist; bei <see cref="ClaudeProgramState.Unknown"/> nicht (Kopf).</summary>
    public static void EnsureStartable(string executable)
    {
        if (Inspect(executable) == ClaudeProgramState.NotAProgram)
            throw new ClaudeProgramNotReadyException(SessionText);
    }

    /// <summary>Zustand der Programmdatei für Läufe automatischer Aufgaben; null, wenn nicht geprüft wird (Prüf-Programm,
    /// Rückfall über cmd.exe, kein Claude).</summary>
    public static ClaudeProgramState? TaskState(ClaudeLaunch? claude, string? testClaude) =>
        testClaude is not null || claude is not { ViaCmd: false } launch ? null : Inspect(launch.Executable);

    /// <summary>Entscheidung „warten oder starten“: Programm nie; Platzhalter immer; fehlende Datei, solange sie weniger als
    /// <see cref="MissingWaitLimit"/> fehlt (<paramref name="missingFor"/>); unbekannt nur in der Wartephase.</summary>
    public static bool ShouldWait(ClaudeProgramState state, bool waiting, TimeSpan missingFor) => state switch
    {
        ClaudeProgramState.NotAProgram => true,
        ClaudeProgramState.Missing => missingFor < MissingWaitLimit,
        ClaudeProgramState.Unknown => waiting,
        _ => false,
    };
}
