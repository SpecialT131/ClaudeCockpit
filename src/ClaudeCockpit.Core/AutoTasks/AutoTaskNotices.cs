// AutoTaskNotices.cs – Hinweise der Läufe automatischer Aufgaben: wann ein Toast kommt, Tag des letzten
//                      Kontingent-Toasts (task-runs\notices.json), Zahl der ungesehenen Läufe (Punkt am Knopf), Texte
// Stand: 2026-12-18
using System.Buffers;
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Hinweise der Läufe automatischer Aufgaben. Regeln im Kopf der Datei.</summary>
public static class AutoTaskNotices
{
    /// <summary>Text des Kontingent-Toasts.</summary>
    public static string QuotaBody => TaskTexts.Current.QuotaToastBody;

    private const int FormatVersion = 1;
    private const string DayFormat = "yyyy-MM-dd";

    /// <summary>Soll das Ende von <paramref name="run"/> einen Toast zeigen? <paramref name="task"/> null = Aufgabe nicht
    /// (mehr) bekannt; <paramref name="lastQuotaToast"/> = Tag des letzten Kontingent-Toasts (<see cref="ReadLastQuotaToast"/>).</summary>
    public static bool ShouldToast(AutoTaskRunRecord run, AutoTask? task, DateOnly today, DateOnly? lastQuotaToast)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.State switch
        {
            AutoTaskRunState.Done => task?.ToastOnDone == true,
            AutoTaskRunState.ToolDenied or AutoTaskRunState.Error or AutoTaskRunState.BudgetLimit
                or AutoTaskRunState.TimeLimit or AutoTaskRunState.Aborted => true,
            AutoTaskRunState.QuotaExhausted => lastQuotaToast != today,
            _ => false,   // Stopped, Waiting, Running, unbekannt
        };
    }

    /// <summary>Tag des letzten Kontingent-Toasts aus <paramref name="noticesFile"/>; fehlt oder unlesbar → null (wirft
    /// nie).</summary>
    public static DateOnly? ReadLastQuotaToast(string noticesFile)
    {
        ArgumentNullException.ThrowIfNull(noticesFile);
        if (AutoTaskStore.ReadSmallFile(noticesFile) is not { } raw) return null;
        using var doc = AutoTaskStore.ParseDocument(raw);   // UTF-8, BOM, keine Kommentare, keine doppelten Schlüssel
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var root = doc.RootElement;
        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number) || number != FormatVersion)
            return null;
        if (!root.TryGetProperty("lastQuotaToast", out var day) || day.ValueKind != JsonValueKind.String) return null;
        try
        {
            return DateOnly.TryParseExact(day.GetString(), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
                ? value
                : null;
        }
        catch (InvalidOperationException)
        {
            return null;   // ein Text mit einzelnem Ersatzzeichen (\ud800)
        }
    }

    /// <summary>Schreibt <paramref name="day"/> als Tag des letzten Kontingent-Toasts atomar nach
    /// <paramref name="noticesFile"/> (legt den Ordner an); wirft bei einem Datei-Fehler.</summary>
    public static void WriteLastQuotaToast(string noticesFile, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(noticesFile);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, AutoTaskStore.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            writer.WriteString("lastQuotaToast", day.ToString(DayFormat, CultureInfo.InvariantCulture));
            writer.WriteEndObject();
        }
        AutoTaskStore.WriteAtomic(noticesFile, buffer.WrittenSpan);
    }

    /// <summary>Zahl der beendeten, ungesehenen Läufe der Aufgaben <paramref name="tasks"/> unter
    /// <paramref name="runsRoot"/>, die einen Punkt am Knopf verdienen; wirft nie.</summary>
    public static int UnseenCount(string runsRoot, IReadOnlyList<AutoTask> tasks)
    {
        ArgumentNullException.ThrowIfNull(runsRoot);
        ArgumentNullException.ThrowIfNull(tasks);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var task in tasks)
        {
            if (task is null || !AutoTask.IsValidId(task.Id) || !done.Add(task.Id)) continue;
            // nur die Läufe, die das Fenster zeigt
            foreach (var folder in AutoTaskRunFolders.ListRuns(runsRoot, task.Id).Take(AutoTaskView.MaxRunsShown))
            {
                if (AutoTaskRunFolders.IsSeen(folder)) continue;
                if (AutoTaskRunRecord.Read(folder) is { } run && Shown(run, task.Id, folder) && Deserves(run.State, task)) count++;
            }
        }
        return count;
    }

    /// <summary>Zahl der Aufgaben mit „bitte prüfen“; wirft nie (außer ArgumentNullException).</summary>
    public static int ReviewCount(IReadOnlyList<AutoTask> tasks)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var task in tasks)
        {
            if (task is null || !AutoTask.IsValidId(task.Id) || !done.Add(task.Id)) continue;   // wie UnseenCount
            if (task.NeedsReview) count++;
        }
        return count;
    }

    /// <summary>Zeigt das Fenster diesen Lauf? run.json nennt dieselbe Aufgabe und denselben Lauf wie sein Ordner (ordinal,
    /// wie AutoTaskStateReader).</summary>
    private static bool Shown(AutoTaskRunRecord run, string taskId, string folder) =>
        string.Equals(run.TaskId, taskId, StringComparison.Ordinal)
        && string.Equals(run.RunId, Path.GetFileName(folder), StringComparison.Ordinal);

    /// <summary>Titel und Text des Toasts zum Ende von <paramref name="run"/> (Regeln im Kopf); Text leer = keiner.</summary>
    public static (string Title, string Body) Texts(AutoTaskRunRecord run, AutoTask? task)
    {
        ArgumentNullException.ThrowIfNull(run);
        var texts = TaskTexts.Current;
        var titlePrefix = texts.ToastTaskWord;
        var word = texts.ToastState(run.State);
        var body = run.State == AutoTaskRunState.QuotaExhausted ? texts.QuotaToastBody : string.Empty;
        var suffix = ": " + word;
        // Platz für den Namen: „Aufgabe “ + Name + „: ‹Zustand›“ ≤ MaxToastTitle
        var nameMax = HostTexts.MaxToastTitle - titlePrefix.Length - 1 - suffix.Length;
        var name = TextUtil.CleanLine(task?.Name, nameMax);
        var title = name.Length == 0 ? titlePrefix + suffix : $"{titlePrefix} {name}{suffix}";
        return (TextUtil.CleanLine(title, HostTexts.MaxToastTitle), body);
    }

    /// <summary>Verdient ein beendeter, ungesehener Lauf im Zustand <paramref name="state"/> den Punkt?</summary>
    private static bool Deserves(AutoTaskRunState state, AutoTask task) => state switch
    {
        AutoTaskRunState.Done => task.ToastOnDone,
        AutoTaskRunState.ToolDenied or AutoTaskRunState.QuotaExhausted or AutoTaskRunState.Error
            or AutoTaskRunState.BudgetLimit or AutoTaskRunState.TimeLimit or AutoTaskRunState.Aborted => true,
        _ => false,   // Stopped, Waiting, Running, unbekannt
    };
}
