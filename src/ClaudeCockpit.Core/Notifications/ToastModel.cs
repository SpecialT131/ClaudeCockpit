// ToastModel.cs – Modell der Windows-Benachrichtigungen: Inhalt eines Toasts (ToastContent), Ziel eines Klicks
//                 (ToastTarget), das launch-Argument (ToastLaunch) und die Tags (ToastTags)
// Zweck: Die Regeln bilden
//        Toasts nach diesem Modell, der Host zeigt sie über die XML-API (Texte nur als Textknoten) und wertet den
//        Klick aus. Reine Logik ohne Windows-API, testbar ohne Fenster; alle Typen sind unveränderlich bzw.
//        zustandslos und damit thread-sicher (TryParse läuft im Rückruf Activated auf dem Thread-Pool).
// Stand: 2026-12-17
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Notifications;

/// <summary>Ein Toast des Cockpits.</summary>
/// <param name="Tag">Tag (<see cref="ToastTags.For"/>, höchstens 64 Zeichen); ein neuer Toast mit gleichem Tag ersetzt den alten.</param>
/// <param name="Title">Titel (höchstens <see cref="HostTexts.MaxToastTitle"/> Zeichen, ohne Steuerzeichen).</param>
/// <param name="Body">Text oder null (höchstens <see cref="HostTexts.MaxToastBody"/> Zeichen, ohne Steuerzeichen).</param>
/// <param name="Launch">Argument des Klicks (<see cref="ToastLaunch.Build"/>).</param>
/// <param name="SuppressPopup">true = nur in der Mitteilungszentrale ersetzen, ohne neues Aufpoppen.</param>
public sealed record ToastContent(string Tag, string Title, string? Body, string Launch, bool SuppressPopup = false);

/// <summary>Ziel eines Klicks auf einen Toast: <c>main</c>, <c>window</c> (beide ohne
/// <see cref="Key"/>), <c>run</c> (Schlüssel des Laufs), <c>agent</c> (Kennung des Agenten) oder <c>task</c>.</summary>
public sealed record ToastTarget(string Kind, string? Key)
{
    /// <summary>Art „Fenster „Aufgaben“ beim Lauf <see cref="Key"/>“.</summary>
    public const string TaskKind = "task";

    /// <summary>Art „Hauptfenster nach vorn“.</summary>
    public const string MainKind = "main";

    /// <summary>Art „Agentenfenster nach vorn ohne Ziel“.</summary>
    public const string WindowKind = "window";

    /// <summary>Art „Agentenfenster mit dem Lauf <see cref="Key"/>“.</summary>
    public const string RunKind = "run";

    /// <summary>Art „Agentenfenster mit dem Agenten <see cref="Key"/>“.</summary>
    public const string AgentKind = "agent";

    /// <summary>Art „Dialog der Update-Funktion öffnen“; gültig nur ohne <see cref="Key"/>.</summary>
    public const string UpdateKind = "update";

    /// <summary>true bei einem Ziel <c>agent</c> mit „bg:“-Kennung: Rahmen „Hintergrund“.</summary>
    public static bool IsBackground(ToastTarget? target) =>
        target is { Kind: AgentKind, Key: { } key } && key.StartsWith(BackgroundSessionDto.AttentionPrefix, StringComparison.Ordinal);

    /// <summary>Hauptfenster nach vorn.</summary>
    public static ToastTarget Main { get; } = new(MainKind, null);

    /// <summary>Agentenfenster nach vorn, ohne Lauf oder Agenten.</summary>
    public static ToastTarget Window { get; } = new(WindowKind, null);

    /// <summary>Agentenfenster mit dem Lauf <paramref name="runKey"/>.</summary>
    public static ToastTarget Run(string runKey) => new(RunKind, runKey);

    /// <summary>Agentenfenster mit dem Agenten <paramref name="agentId"/>.</summary>
    public static ToastTarget Agent(string agentId) => new(AgentKind, agentId);

    /// <summary>Fenster „Aufgaben“ beim Lauf <paramref name="runId"/> der Aufgabe <paramref name="taskId"/> (Schlüssel
    /// „‹aufgabe›/‹lauf›“; gültig nur nach <see cref="IsValid"/>).</summary>
    public static ToastTarget TaskRun(string taskId, string runId)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(runId);
        return new(TaskKind, taskId + "/" + runId);
    }

    /// <summary>true, wenn <see cref="ToastLaunch.Build"/> das Ziel annimmt: <c>main</c>/<c>window</c> ohne Schlüssel,
    /// <c>run</c> mit gültigem runKey, <c>agent</c> mit gültiger Kennung ohne einsames Ersatzzeichen, <c>task</c> mit
    /// „‹aufgabe›/‹lauf›“ (<see cref="AutoTask.IsValidId"/>, <see cref="AutoTaskRunFolders.IsRunId"/>).</summary>
    public bool IsValid => Kind switch
    {
        MainKind or WindowKind or UpdateKind => Key is null,
        RunKind => WebMessageParser.IsValidRunKey(Key),
        AgentKind => WebMessageParser.IsValidAgentId(Key) && IsWellFormedUtf16(Key!),
        TaskKind => SplitTaskKey(Key, out _, out _),
        _ => false,
    };

    /// <summary>Kennung der Aufgabe und des Laufs eines gültigen Ziels <c>task</c>; jede andere Art und jeder ungültige
    /// Schlüssel → false (beide null). Wirft nie.</summary>
    public bool TryGetTaskRun([NotNullWhen(true)] out string? taskId, [NotNullWhen(true)] out string? runId)
    {
        taskId = null;
        runId = null;
        return Kind == TaskKind && SplitTaskKey(Key, out taskId, out runId);
    }

    /// <summary>„‹aufgabe›/‹lauf›“ mit genau einem „/“, Kennung nach <see cref="AutoTask.IsValidId"/>, Lauf nach
    /// <see cref="AutoTaskRunFolders.IsRunId"/>.</summary>
    private static bool SplitTaskKey(string? key, [NotNullWhen(true)] out string? taskId, [NotNullWhen(true)] out string? runId)
    {
        taskId = null;
        runId = null;
        if (key is null) return false;
        var slash = key.IndexOf('/');
        if (slash < 0) return false;
        var task = key[..slash];
        var run = key[(slash + 1)..];
        if (!AutoTask.IsValidId(task) || !AutoTaskRunFolders.IsRunId(run)) return false;
        taskId = task;
        runId = run;
        return true;
    }

    /// <summary>Kein einsames Ersatzzeichen (sonst gäbe die URL-Kodierung nicht denselben Text zurück).</summary>
    private static bool IsWellFormedUtf16(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(s[i])) return false;
        }
        return true;
    }
}

/// <summary>launch-Argument eines Toasts: bilden und streng lesen (Regeln im Kopf der Datei).</summary>
public static class ToastLaunch
{
    /// <summary>Längste Form, die <see cref="Build"/> schreiben kann (Kennung mit 200 Zeichen, je Zeichen höchstens 9
    /// Zeichen kodiert, dazu Prozessnummer und Feldnamen), aufgerundet; längere Texte lehnt <see cref="TryParse"/> sofort ab.</summary>
    public const int MaxLength = 2048;

    private const string PidField = "cockpit=";
    private const string TargetField = "target=";
    private const string RunPrefix = ToastTarget.RunKind + ":";
    private const string AgentPrefix = ToastTarget.AgentKind + ":";
    private const string TaskPrefix = ToastTarget.TaskKind + ":";

    /// <summary>„cockpit=‹pid›;target=…“; <paramref name="pid"/> ≤ 0 → <see cref="ArgumentOutOfRangeException"/>, ein
    /// ungültiges Ziel (<see cref="ToastTarget.IsValid"/>) → <see cref="ArgumentException"/>.</summary>
    public static string Build(int pid, ToastTarget target)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        ArgumentNullException.ThrowIfNull(target);
        if (!target.IsValid) throw new ArgumentException("Ungültiges Ziel eines Toasts.", nameof(target));
        var value = target.Kind switch
        {
            ToastTarget.RunKind => RunPrefix + Uri.EscapeDataString(target.Key!),
            ToastTarget.AgentKind => AgentPrefix + Uri.EscapeDataString(target.Key!),
            ToastTarget.TaskKind => TaskPrefix + Uri.EscapeDataString(target.Key!),
            _ => target.Kind,
        };
        return string.Create(CultureInfo.InvariantCulture, $"{PidField}{pid};{TargetField}{value}");
    }

    /// <summary>Liest ein launch-Argument, das <see cref="Build"/> geschrieben hat; jede andere Form → false (pid 0,
    /// Ziel null). Wirft nie.</summary>
    public static bool TryParse(string? launch, out int pid, [MaybeNullWhen(false)] out ToastTarget target)
    {
        pid = 0;
        target = null;
        if (string.IsNullOrEmpty(launch) || launch.Length > MaxLength) return false;
        var sep = launch.IndexOf(';');
        if (sep < 0 || launch.IndexOf(';', sep + 1) >= 0) return false;
        var first = launch.AsSpan(0, sep);
        var second = launch.AsSpan(sep + 1);
        if (!first.StartsWith(PidField, StringComparison.Ordinal) || !TryParsePid(first[PidField.Length..], out var p)) return false;
        if (!second.StartsWith(TargetField, StringComparison.Ordinal)) return false;
        var t = ParseTarget(second[TargetField.Length..].ToString());
        if (t is null) return false;
        pid = p;
        target = t;
        return true;
    }

    /// <summary>1 … int.MaxValue, nur ASCII-Ziffern (<see cref="NumberStyles.None"/> nimmt keine anderen, kein Vorzeichen,
    /// keinen Leerraum), ohne führende Null.</summary>
    private static bool TryParsePid(ReadOnlySpan<char> s, out int pid)
    {
        pid = 0;
        if (s.Length is 0 or > 10 || s[0] == '0') return false;
        return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out pid) && pid > 0;
    }

    private static ToastTarget? ParseTarget(string value)
    {
        if (value == ToastTarget.MainKind) return ToastTarget.Main;
        if (value == ToastTarget.WindowKind) return ToastTarget.Window;
        if (value == ToastTarget.UpdateKind) return new ToastTarget(ToastTarget.UpdateKind, null);
        ToastTarget? target = null;
        if (value.StartsWith(RunPrefix, StringComparison.Ordinal) && Decode(value[RunPrefix.Length..]) is { } run)
            target = ToastTarget.Run(run);
        else if (value.StartsWith(AgentPrefix, StringComparison.Ordinal) && Decode(value[AgentPrefix.Length..]) is { } agent)
            target = ToastTarget.Agent(agent);
        else if (value.StartsWith(TaskPrefix, StringComparison.Ordinal) && Decode(value[TaskPrefix.Length..]) is { } task)
            target = new ToastTarget(ToastTarget.TaskKind, task);
        return target is { IsValid: true } ? target : null;
    }

    /// <summary>Entschlüsselt einen Schlüssel; null, wenn er leer oder nicht in der kanonischen Form von
    /// <see cref="Uri.EscapeDataString(string)"/> kodiert ist (rohe Sonderzeichen, kleine Hexziffern, kein UTF-8).</summary>
    private static string? Decode(string encoded)
    {
        if (encoded.Length == 0) return null;
        try
        {
            var decoded = Uri.UnescapeDataString(encoded);
            return string.Equals(Uri.EscapeDataString(decoded), encoded, StringComparison.Ordinal) ? decoded : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }
}

/// <summary>Tags der Toasts.</summary>
public static class ToastTags
{
    /// <summary>Höchstlänge von Tag und Group unter Windows.</summary>
    public const int MaxLength = 64;

    /// <summary>Ein Toast für alle Wartenden (Freigaben und Fragen).</summary>
    public const string Wait = "wait";

    /// <summary>Claude fertig bzw. Runde mit Fehler.</summary>
    public const string MainDone = "main-done";

    /// <summary>Agentenfenster bereit.</summary>
    public const string Window = "window";

    /// <summary>Präfix je Lauf: <c>run-‹runKey›</c>.</summary>
    public const string RunPrefix = "run";

    /// <summary>Präfix je Agent: <c>agent-‹id›</c>.</summary>
    public const string AgentPrefix = "agent";

    /// <summary>Präfix je Lauf einer automatischen Aufgabe: <c>task-‹aufgabe›/‹lauf›</c>.</summary>
    public const string TaskPrefix = "task";

    /// <summary>Ein Toast für „Update bereit“ bzw. „Update nicht vertrauenswürdig“.</summary>
    public const string Update = "update";

    /// <summary>Zeichen der Prüfsumme in einem gekürzten Tag.</summary>
    private const int HashChars = 16;

    /// <summary>
    /// <paramref name="key"/> null → <paramref name="prefix"/>; ist „‹prefix›-‹key›“ höchstens 64 Zeichen, wörtlich; sonst
    /// „‹prefix›-“ und die ersten 16 Hexzeichen (klein) von SHA-256(UTF-8 von <paramref name="key"/>). Ein leeres Präfix
    /// oder eines, mit dem die gekürzte Form über 64 Zeichen käme (über 47), wirft.
    /// </summary>
    public static string For(string prefix, string? key)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        if (prefix.Length + 1 + HashChars > MaxLength)
            throw new ArgumentException("Präfix eines Tags zu lang.", nameof(prefix));
        if (key is null) return prefix;
        if (prefix.Length + 1 + key.Length <= MaxLength) return prefix + "-" + key;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return prefix + "-" + Convert.ToHexStringLower(hash, 0, HashChars / 2);
    }
}
