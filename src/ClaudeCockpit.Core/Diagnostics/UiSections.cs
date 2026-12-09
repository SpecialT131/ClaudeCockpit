// UiSections.cs – die festen Namen der Abschnitte des UI-Threads (UiActivity)
// Zweck: Hänger-Diagnose: alle Namen an einer Stelle, damit im Protokoll
//        nie etwas anderes steht. Literale oder einmalig angelegte Texte; kein Aufruf im Betrieb belegt Speicher.
// Stand: 2026-12-01
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;

namespace ClaudeCockpit.Core.Diagnostics;

/// <summary>Feste Namen der Abschnitte (Regeln im Kopf der Datei).</summary>
public static class UiSections
{
    public const string AgentTick = "Agenten-Takt";
    public const string PageMessage = "Nachricht einer Seite";
    public const string CentralCommand = "Befehl der Zentrale";

    // Anzeige claude.ai im Hauptfenster
    public const string ArtifactShow = "Anzeige claude.ai: zeigen";
    public const string ArtifactLoad = "Anzeige claude.ai: laden";
    public const string ArtifactControl = "Anzeige claude.ai: Steuerelement anlegen";
    public const string ArtifactPlacement = "Anzeige claude.ai: Lage";

    // Reiter der Anzeige in der Zentrale
    public const string TabOpen = "Reiter der Zentrale: zeigen";
    public const string TabLoad = "Reiter der Zentrale: laden";
    public const string TabControl = "Reiter der Zentrale: Steuerelement anlegen";
    public const string TabVisibility = "Reiter der Zentrale: Sichtbarkeit";
    public const string TabChanged = "Reiter der Zentrale: Stand";

    // Fenster
    public const string Activate = "Aktivieren: Fokus";
    public const string FramePlace = "Rahmen: legen";
    public const string FrameFinish = "Rahmen: Abschluss";
    public const string FrameRelease = "Rahmen: lösen";

    // Windows
    public const string ToastCheck = "Toasts: prüfen";
    public const string ToastShow = "Toasts: zeigen";
    public const string ToastRemove = "Toasts: entfernen";
    public const string TaskbarIcon = "Taskleiste: Symbol";
    public const string TaskbarFlash = "Taskleiste: Blinken";

    private static readonly ConcurrentDictionary<string, string> s_messages = new(StringComparer.Ordinal);

    private static readonly FrozenDictionary<Central.CentralCommand, string> s_commands =
        Enum.GetValues<Central.CentralCommand>().ToFrozenDictionary(
            c => c, c => "Befehl " + ((int)c).ToString(CultureInfo.InvariantCulture));

    private static readonly string[] s_tickParts =
        [.. Enum.GetValues<AgentTickPart>().Select(p => "Agenten-Takt: " + (p == AgentTickPart.PollRest ? "Poll-Rest" : AgentTickMeter.Name(p)))];

    public static string Message(string? type)
    {
        if (type is null) return PageMessage;
        if (s_messages.TryGetValue(type, out var known)) return known;
        if (type.Length is 0 or > 40) return PageMessage;
        foreach (var c in type)
            if (c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return PageMessage;
        return s_messages.GetOrAdd(type, "Nachricht " + type);
    }

    public static string Command(Central.CentralCommand command) => s_commands.GetValueOrDefault(command, CentralCommand);

    public static string TickPart(AgentTickPart part) => s_tickParts[(int)part];
}
