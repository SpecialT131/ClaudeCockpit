// AutoTaskRequest.cs – Wünsche an den Ausführer als Dateien requests\‹guid›.json: schreiben und abholen
// Stand: 2026-12-18
using System.Text.Json;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Ein Wunsch an den Ausführer: Art (<see cref="RunNow"/>, <see cref="Stop"/>, <see cref="AllowAndRun"/>,
/// <see cref="AllowAutoAndRun"/>), Aufgabe, optional der Lauf, bei den Arten des Erlaubens die Regeln. Regeln im Kopf der
/// Datei.</summary>
public sealed record AutoTaskRequest(string Kind, string TaskId, string? RunId, IReadOnlyList<string>? Rules)
{
    /// <summary>„Jetzt starten“.</summary>
    public const string RunNow = "run-now";

    /// <summary>„Stoppen“ eines laufenden Laufs.</summary>
    public const string Stop = "stop";

    /// <summary>„Erlauben und erneut starten“: Regeln zu den erlaubten Werkzeugen, dann wie <see cref="RunNow"/>.</summary>
    public const string AllowAndRun = "allow-and-run";

    /// <summary>„Erlauben und erneut starten“ mit Freigabemodus „Automatisch“: wie <see cref="AllowAndRun"/>, dazu der Modus;
    /// die Regeln dürfen leer sein. Eigene Art statt eines Felds.</summary>
    public const string AllowAutoAndRun = "allow-auto-and-run";

    /// <summary>Größte Anfrage-Datei in Bytes (64 KiB).</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>Regeln (nur bei <see cref="AllowAndRun"/> und <see cref="AllowAutoAndRun"/>). Gespeichert als
    /// <see cref="ValueList"/> (Vergleich nach Inhalt).</summary>
    public IReadOnlyList<string>? Rules { get; init => field = Copy(value); } = Copy(Rules);

    /// <summary>Gewünschter Freigabemodus, nur aus der Art: <see cref="ApprovalMode.Auto"/> bei <see cref="AllowAutoAndRun"/>,
    /// sonst null (der Modus der Aufgabe bleibt). Berechnet, zählt nicht zur Gleichheit.</summary>
    public ApprovalMode? Approval => Kind == AllowAutoAndRun ? ApprovalMode.Auto : null;

    private static ValueList? Copy(IReadOnlyList<string>? rules) => rules is null ? null : new ValueList(rules);

    /// <summary>Anfrage „Erlauben und erneut starten“: <paramref name="approval"/> <see cref="ApprovalMode.Auto"/> →
    /// <see cref="AllowAutoAndRun"/>, null → <see cref="AllowAndRun"/> (wie 1.4.0); jeder andere Modus →
    /// <see cref="ArgumentOutOfRangeException"/>. Geprüft wird beim Schreiben (<see cref="Write"/>).</summary>
    public static AutoTaskRequest Allow(string taskId, string? runId, IReadOnlyList<string> rules, ApprovalMode? approval)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(rules);
        var kind = approval switch
        {
            null => AllowAndRun,
            ApprovalMode.Auto => AllowAutoAndRun,
            _ => throw new ArgumentOutOfRangeException(nameof(approval), approval, "Erlauben kennt nur „Automatisch“ oder keinen Modus."),
        };
        return new AutoTaskRequest(kind, taskId, runId, rules);
    }

    /// <summary>Schreibt <paramref name="request"/> als neue Datei <c>‹guid›.json</c> in <paramref name="requestsFolder"/>
    /// und liefert ihren vollen Pfad. Ungültige Anfrage → <see cref="ArgumentException"/>; Datei-Fehler werfen.</summary>
    public static string Write(string requestsFolder, AutoTaskRequest request)
    {
        ArgumentNullException.ThrowIfNull(requestsFolder);
        ArgumentNullException.ThrowIfNull(request);
        if (Check(request) is { } reason)
            throw new ArgumentException($"Anfrage ungültig: {reason}.", nameof(request));
        var bytes = Serialize(request);
        if (bytes.Length > MaxBytes)
            throw new ArgumentException("Anfrage ungültig: größer als 64 KiB.", nameof(request));
        var path = Path.GetFullPath(Path.Combine(requestsFolder, Guid.NewGuid().ToString("D") + Extension));
        AutoTaskStore.WriteAtomic(path, bytes);
        return path;
    }

    /// <summary>Holt alle Anfragen ab (liest und löscht sie), älteste zuerst; Unlesbares löscht es und meldet es an
    /// <paramref name="warning"/>. Regeln im Kopf der Datei.</summary>
    public static IReadOnlyList<AutoTaskRequest> TakeAll(string requestsFolder, Action<string>? warning = null,
                                                         Func<string, bool>? accept = null)
    {
        ArgumentNullException.ThrowIfNull(requestsFolder);
        FileInfo[] files;
        try
        {
            files = new DirectoryInfo(requestsFolder).GetFiles();
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return [];
        }

        var requests = new List<AutoTaskRequest>();
        foreach (var file in files
                     .Where(f => string.Equals(f.Extension, Extension, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(f => f.CreationTimeUtc)
                     .ThenBy(f => f.Name, StringComparer.Ordinal))
        {
            // Eine Verknüpfung nie öffnen: „Löschen beim Schließen“ träfe sonst ihr Ziel. Nur die
            // Verknüpfung selbst entfernen (File.Delete folgt ihr nicht).
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                try
                {
                    File.Delete(file.FullName);
                }
                catch (Exception e) when (AutoTaskStore.IsFileError(e))
                {
                    // bleibt liegen; beim nächsten Mal wieder übergangen
                }
                warning?.Invoke($"Anfrage {Label(file.Name)} ist eine Verknüpfung und wurde entfernt.");   // de: Protokoll
                continue;
            }
            if (accept is not null && IsRefused(file.FullName, accept)) continue;   // bleibt unberührt liegen
            if (!TryTake(file.FullName, out var raw, out var tooLarge))
                continue;   // offen oder nicht zugänglich: beim nächsten Mal
            AutoTaskRequest? request = null;
            var reason = "größer als 64 KiB";   // de: Protokoll
            if (!tooLarge) request = Parse(raw!, out reason);
            if (request is not null)
            {
                requests.Add(request);
                continue;
            }
            warning?.Invoke($"Anfrage {Label(file.Name)} ist unlesbar und wurde gelöscht: {reason}.");   // de: Protokoll
        }
        return requests;
    }

    private const string Extension = ".json";

    /// <summary>Versuche von <see cref="Withdraw(string)"/>, solange jemand die Datei offen hält.</summary>
    internal const int WithdrawAttempts = 4;

    /// <summary>Pause zwischen zwei Versuchen von <see cref="Withdraw(string)"/>.</summary>
    internal static readonly TimeSpan WithdrawDelay = TimeSpan.FromMilliseconds(50);

    /// <summary>Nimmt eine eigene Anfrage zurück (das Fenster „Aufgaben“ nach 10 s; Regeln im Kopf, „Withdraw“): true = sie
    /// lag noch und ist gelöscht (nicht abgeholt); false = sie fehlt (abgeholt) oder bleibt offen (wird gerade abgeholt).
    /// Blockiert bis ≈ 150 ms – nie auf dem UI-Thread. Wirft nie (außer ArgumentNullException).</summary>
    public static bool Withdraw(string path) => Withdraw(path, WithdrawAttempts, WithdrawDelay);

    internal static bool Withdraw(string path, int attempts, TimeSpan delay)
    {
        ArgumentNullException.ThrowIfNull(path);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Wie TakeAll: exklusiv mit „Löschen beim Schließen“ – wer sie öffnet, hat sie.
                using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1, FileOptions.DeleteOnClose);
                return true;
            }
            catch (IOException e) when (IsSharingViolation(e) && attempt < attempts)
            {
                Thread.Sleep(delay);   // offen bei jemandem, der vielleicht nur liest: kurz warten
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                return false;   // fehlt (abgeholt), bleibt offen (wird abgeholt) oder nicht zugänglich
            }
        }
    }

    /// <summary>ERROR_SHARING_VIOLATION (32) bzw. ERROR_LOCK_VIOLATION (33) als HResult.</summary>
    private static bool IsSharingViolation(IOException e) => (e.HResult & 0xFFFF) is 32 or 33;

    /// <summary>Die Datei lässt sich lesen, ist gültig und ihre Art ist nicht angenommen: sie bleibt liegen. Alles andere
    /// (nicht lesbar, offen, ungültig) geht den normalen Weg von TakeAll (Warnung und Löschen).</summary>
    private static bool IsRefused(string path, Func<string, bool> accept)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096);
            if (stream.Length > MaxBytes) return false;
            var raw = new byte[stream.Length];
            stream.ReadExactly(raw);
            return Parse(raw, out _) is { } request && !accept(request.Kind);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return false;
        }
    }

    /// <summary>Öffnet die Datei exklusiv mit „Löschen beim Schließen“ und liest sie (bis <see cref="MaxBytes"/>); false,
    /// wenn sie sich nicht öffnen lässt (bleibt liegen).</summary>
    private static bool TryTake(string path, out byte[]? raw, out bool tooLarge)
    {
        raw = null;
        tooLarge = false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, bufferSize: 4096,
                                              FileOptions.DeleteOnClose);
            if (stream.Length > MaxBytes)
            {
                tooLarge = true;
                return true;
            }
            raw = new byte[stream.Length];
            stream.ReadExactly(raw);
            return true;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return false;
        }
    }

    /// <summary>Für Warnungen: der Name nur, wenn er eine GUID ist.</summary>
    private static string Label(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        return Guid.TryParse(stem, out _) ? $"„{stem}{Extension}“" : "mit fremdem Namen";   // de: Protokoll
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Inhalt

    /// <summary>Grund, warum die Anfrage ungültig ist, oder null.</summary>
    private static string? Check(AutoTaskRequest request)
    {
        if (request.Kind is not (RunNow or Stop or AllowAndRun or AllowAutoAndRun))
            return "unbekannte Art";   // de: Protokoll
        if (!AutoTask.IsValidId(request.TaskId))
            return "keine gültige Kennung der Aufgabe";   // de: Protokoll
        if (request.RunId is not null && !AutoTaskRunFolders.IsRunId(request.RunId))
            return "keine gültige Kennung des Laufs";   // de: Protokoll
        if (request.Kind is not (AllowAndRun or AllowAutoAndRun))
            return request.Rules is null ? null : "Regeln gibt es nur bei „allow-and-run“ und „allow-auto-and-run“";   // de: Protokoll
        // allow-auto-and-run: die Liste muss stehen, darf aber leer sein (nur der Modus); allow-and-run wie 1.4.0.
        if (request.Kind == AllowAutoAndRun && request.Rules is null)
            return "„allow-auto-and-run“ ohne „rules“";   // de: Protokoll
        if (request.Rules is not { } rules || (request.Kind == AllowAndRun && rules.Count == 0))
            return "„allow-and-run“ ohne Regeln";   // de: Protokoll
        if (rules.Any(string.IsNullOrWhiteSpace))
            return "eine Regel ist leer";   // de: Protokoll
        return rules.All(IsCleanText) ? null : "eine Regel enthält Steuerzeichen oder ungültige Zeichen";   // de: Protokoll
    }

    /// <summary>Ohne Steuerzeichen und ohne einzelne Ersatzzeichen (UTF-16 ohne Paar ließe sich nicht als UTF-8
    /// schreiben).</summary>
    private static bool IsCleanText(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsControl(c)) return false;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                i++;
            else if (char.IsSurrogate(c))
                return false;
        }
        return true;
    }

    private static byte[] Serialize(AutoTaskRequest request)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, AutoTaskStore.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", request.Kind);
            writer.WriteString("taskId", request.TaskId);
            if (request.RunId is { } runId) writer.WriteString("runId", runId);
            if (request.Rules is { } rules)
            {
                writer.WriteStartArray("rules");
                foreach (var rule in rules) writer.WriteStringValue(rule);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
        return buffer.ToArray();
    }

    private static AutoTaskRequest? Parse(byte[] raw, out string reason)
    {
        using var document = AutoTaskStore.ParseDocument(raw);
        if (document is null)
        {
            reason = "kein gültiges JSON in UTF-8";   // de: Protokoll
            return null;
        }
        try
        {
            return Parse(document.RootElement, out reason);
        }
        catch (InvalidOperationException)   // Text mit einzelnem Ersatzzeichen (\ud800): GetString wirft
        {
            reason = "ein Text enthält ungültige Zeichen";   // de: Protokoll
            return null;
        }
    }

    private static AutoTaskRequest? Parse(JsonElement root, out string reason)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            reason = "kein JSON-Objekt";   // de: Protokoll
            return null;
        }
        if (!Text(root, "kind", out var kind, out reason)) return null;
        if (kind is null)
        {
            reason = "„kind“ fehlt";   // de: Protokoll
            return null;
        }
        if (!Text(root, "taskId", out var taskId, out reason)) return null;
        if (taskId is null)
        {
            reason = "„taskId“ fehlt";   // de: Protokoll
            return null;
        }
        if (!Text(root, "runId", out var runId, out reason)) return null;

        List<string>? rules = null;
        if (root.TryGetProperty("rules", out var list) && list.ValueKind != JsonValueKind.Null)
        {
            if (list.ValueKind != JsonValueKind.Array)
            {
                reason = "„rules“ ist keine Liste";   // de: Protokoll
                return null;
            }
            rules = [];
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    reason = "eine Regel ist kein Text";   // de: Protokoll
                    return null;
                }
                rules.Add(item.GetString()!);
            }
        }

        var request = new AutoTaskRequest(kind, taskId, runId, rules);
        if (Check(request) is { } invalid)
        {
            reason = invalid;
            return null;
        }
        reason = "";
        return request;
    }

    /// <summary>Text unter <paramref name="key"/>; fehlt oder null → true mit <c>null</c>; anderer Typ → false mit Grund.</summary>
    private static bool Text(JsonElement root, string key, out string? value, out string reason)
    {
        value = null;
        reason = "";
        if (!root.TryGetProperty(key, out var element) || element.ValueKind == JsonValueKind.Null)
            return true;
        if (element.ValueKind != JsonValueKind.String)
        {
            reason = $"„{key}“ ist kein Text";   // de: Protokoll
            return false;
        }
        value = element.GetString();
        return true;
    }
}
