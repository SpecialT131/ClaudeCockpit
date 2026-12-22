// CockpitStatus.cs – Inhalt der Statusdatei je Cockpit, die die Zentrale liest
// Zweck: Jedes Cockpit
//        (Art session) und die Zentrale selbst (Art central) beschreiben sich in einer kleinen JSON-Datei
//        ‹pid›-‹startMs›.json (CockpitStatusPaths, CockpitStatusStore). Die Felder kommen aus den vorhandenen Zuständen
//        des Cockpits; die Zentrale führt sie mit Claudes Daten zusammen.
// Stand: 2026-12-22
using System.Text.Json.Serialization;

namespace ClaudeCockpit.Core.Central;

/// <summary>Inhalt der Statusdatei eines Cockpits oder der Zentrale.</summary>
/// <param name="Kind">Art: <see cref="CockpitStatusKinds.Session"/> oder <see cref="CockpitStatusKinds.Central"/>.</param>
/// <param name="Pid">Prozessnummer.</param>
/// <param name="Started">Startzeit des Prozesses in Unix-Millisekunden (UTC); zusammen mit <paramref name="Pid"/> die
/// Kennung (Prozessnummern werden wiederverwendet).</param>
/// <param name="Hwnd">Handle des Hauptfensters (0 = keins).</param>
/// <param name="Cwd">Arbeitsordner der Sitzung; null bei der Zentrale.</param>
/// <param name="ProjectDir">Claudes Projektordner der Hauptsitzung, sonst null.</param>
/// <param name="SessionId">Kennung der Hauptsitzung (folgt /clear, /resume, compact und /bg), sonst null.</param>
/// <param name="Title">Titel, den Claude währenddessen ins Protokoll schreibt, sonst null.</param>
/// <param name="State">Zustand, bekannte Werte in <see cref="CockpitStates"/>; freier Text.</param>
/// <param name="WaitingFor">Worauf die Sitzung wartet (etwa <c>permission</c>, <c>question</c>); freier Text oder null.</param>
/// <param name="Since">Zeit des letzten Zustandswechsels.</param>
/// <param name="Seen">Zeit, zu der zuletzt irgendein Fenster des Cockpits aktiv war.</param>
/// <param name="Model">Modell der Hauptsitzung; freier Text.</param>
/// <param name="Effort">Effort der Hauptsitzung; freier Text.</param>
/// <param name="Context">Belegung des Kontexts oder null.</param>
/// <param name="Agents">Laufende und wartende Agenten oder null.</param>
/// <param name="Background">Zahl der Hintergrund-Sitzungen dieses Cockpits.</param>
/// <param name="Quota">Letzter Stand des Kontingents aus der Statuszeile (nur mit Weiterleitung), sonst null.</param>
/// <param name="EndHint">Hinweis nach dem Ende oder null.</param>
/// <param name="Updated">Zeit des Schnappschusses; eine Änderung nur hier schreibt die Datei nicht neu.</param>
/// <param name="ClaudePid">Prozessnummer des <c>claude.exe</c> dieses Cockpits, sonst null; damit ordnet die
/// Zentrale Einträge aus <c>claude agents --json</c> dem Cockpit zu.</param>
/// <param name="AttachedTo">Kurzkennung der Hintergrund-Sitzung, an die das Cockpit mit <c>attach ‹id›</c> angehängt ist, sonst null.</param>
/// <param name="Frame">Lage im Rahmen der Zentrale, sonst null – dann fehlt das Feld in der Datei.</param>
/// <param name="ArchiveRoom">Zu wenig Platz am Standardort des Archivs, sonst null – dann fehlt
/// das Feld in der Datei.</param>
/// <param name="ClaudeArgs">Das Cockpit wurde mit eigenen Claude-Argumenten gestartet; nur dann
/// <c>true</c>, sonst fehlt das Feld.</param>
/// <param name="LastInput">Zeit der letzten Eingabe des Nutzers in Unix-Millisekunden,
/// sonst null – dann fehlt das Feld.</param>
/// <param name="PromptEmpty">Die Eingabezeile ist leer (<c>true</c>) oder nicht, null = unbekannt;
/// null lässt das Feld weg.</param>
/// <param name="Ultracode">Ultracode ist in der Sitzung an; nur dann <c>true</c>, sonst
/// fehlt das Feld (aus oder unbekannt).</param>
public sealed record CockpitStatus(
    string Kind,
    int Pid,
    long Started,
    long Hwnd,
    string? Cwd,
    string? ProjectDir,
    string? SessionId,
    string? Title,
    string State,
    string? WaitingFor,
    DateTimeOffset? Since,
    DateTimeOffset? Seen,
    string? Model,
    string? Effort,
    StatusContext? Context,
    StatusAgents? Agents,
    int Background,
    StatusQuota? Quota,
    string? EndHint,
    DateTimeOffset Updated,
    int? ClaudePid = null,
    string? AttachedTo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Frame = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StatusArchiveRoom? ArchiveRoom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ClaudeArgs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? LastInput = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PromptEmpty = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Ultracode = null);

/// <summary>Zu wenig Platz am Standardort des Archivs: Laufwerk, freier Platz und was
/// frei sein muss (<paramref name="NeededBytes"/> = Schätzung + 10 GiB, <c>ArchiveRoom.NeededBytes</c>). Aus einer fremden
/// Datei kann <paramref name="Drive"/> trotz der Angabe null sein.</summary>
public sealed record StatusArchiveRoom(string Drive, long FreeBytes, long NeededBytes);

/// <summary>Belegung des Kontexts: <paramref name="Used"/> Tokens von <paramref name="Size"/> (null = Größe
/// unbekannt).</summary>
public sealed record StatusContext(long Used, long? Size);

public sealed record StatusAgents(int Running, int Waiting);

/// <summary>Kontingent aus der Statuszeile: Fenster mit Prozent und Rücksetzzeit, Zeitpunkt der Meldung
/// <paramref name="At"/>. Gleichheit vergleicht die Fenster nach Inhalt.</summary>
public sealed record StatusQuota(IReadOnlyList<StatusQuotaWindow> Windows, DateTimeOffset At)
{
    /// <summary>Gleich, wenn <see cref="At"/> gleich ist und die Fenster nach Inhalt und Reihenfolge gleichen.</summary>
    public bool Equals(StatusQuota? other) =>
        other is not null
        && At.Equals(other.At)
        && (ReferenceEquals(Windows, other.Windows)
            || (Windows is not null && other.Windows is not null && Windows.SequenceEqual(other.Windows)));

    /// <summary>Gleiche Fenster (Name, Prozent, Rücksetzzeit, Reihenfolge) ohne Rücksicht auf <see cref="At"/>: Jede
    /// Meldung der Statuszeile setzt At neu, das allein ist kein neuer Inhalt.</summary>
    public bool SameWindows(StatusQuota? other) =>
        other is not null
        && (ReferenceEquals(Windows, other.Windows)
            || (Windows is not null && other.Windows is not null && Windows.SequenceEqual(other.Windows)));

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(At);
        if (Windows is not null)
        {
            foreach (var window in Windows) hash.Add(window);
        }
        return hash.ToHashCode();
    }
}

/// <summary>Ein Fenster des Kontingents (etwa „Sitzung“ oder „Woche“): Name wie in Claudes Daten, belegte Prozent,
/// Rücksetzzeit oder null.</summary>
public sealed record StatusQuotaWindow(string Name, int Percent, DateTimeOffset? ResetsAt);

/// <summary>Bekannte Werte von <see cref="CockpitStatus.Kind"/>.</summary>
public static class CockpitStatusKinds
{
    /// <summary>Ein Cockpit mit einer Sitzung.</summary>
    public const string Session = "session";

    /// <summary>Die Zentrale (ohne Sitzung); darüber findet ein Zweitstart sie.</summary>
    public const string Central = "central";
}

/// <summary>Lage eines Cockpits im Rahmen der Zentrale: Feld <c>frame</c> der Statusdatei und der Nachrichten
/// <c>frame-state</c> und <c>central-state</c>.</summary>
public static class CockpitFrameStates
{
    /// <summary>Nie im Rahmen gewesen – nur in den Nachrichten an die Seiten; die Statusdatei schreibt dafür kein
    /// Feld.</summary>
    public const string None = "none";

    /// <summary>Im Rahmen der Zentrale (das Fenster liegt in deren Rechteck bzw. einer Spalte davon).</summary>
    public const string Framed = "framed";

    /// <summary>Gelöst, ein freies Fenster.</summary>
    public const string Detached = "detached";

    /// <summary>Einer der drei Werte (ordinal).</summary>
    internal static bool IsKnown(string? value) => value is None or Framed or Detached;
}

/// <summary>Bekannte Werte von <see cref="CockpitStatus.State"/>. Unbekannte Werte bleiben stehen.</summary>
public static class CockpitStates
{
    public const string Waiting = "waiting";

    /// <summary>Claude arbeitet.</summary>
    public const string Working = "working";

    /// <summary>„Fertig“: nach einer Runde ruhig, das Hauptfenster war seit dem Ende der Runde nicht aktiv.</summary>
    public const string Done = "done";

    /// <summary>„Ruhig“: ruhig und seitdem angesehen.</summary>
    public const string Idle = "idle";

    /// <summary>Claude ist beendet, das Fenster steht noch.</summary>
    public const string Ended = "ended";
}
