// AutoTaskStore.cs – Aufgaben-Datei tasks.json unter einem benannten Mutex: Lesen, Ändern, atomar Schreiben
// Stand: 2026-12-16
using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Inhalt der Aufgaben-Datei: lesbare Aufgaben, Warnungen (je unlesbarem Eintrag eine, bei ganz unlesbarer
/// Datei der Grund) und ob die Datei ganz unlesbar ist (dann nie überschrieben).</summary>
public sealed record AutoTaskFile(IReadOnlyList<AutoTask> Tasks, IReadOnlyList<string> Warnings, bool Unreadable);

/// <summary>Aufgaben-Datei unter dem Mutex <see cref="MutexName"/>. Regeln im Kopf der Datei; der
/// Entwurf aus dem Fenster „Aufgaben“ steht in <c>AutoTaskStore.Draft.cs</c>.</summary>
public static partial class AutoTaskStore
{
    /// <summary>Benannter Mutex, unter dem jedes Cockpit die Aufgaben-Datei liest, ändert und schreibt.</summary>
    public const string MutexName = @"Local\ClaudeCockpit.AutoTasks";

    /// <summary>Größte Datei, die gelesen wird (1 MiB); gilt auch für <c>run.json</c>.</summary>
    internal const int MaxBytes = 1024 * 1024;

    private const int ReasonMax = 120;
    private const string FileName = "tasks.json";
    private const int FormatVersion = 1;
    private const int MoveRetries = 3;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = true,
    };

    internal static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    private static readonly (ScheduleKind Kind, string Name)[] KindNames =
    [
        (ScheduleKind.EveryHours, "everyHours"), (ScheduleKind.Daily, "daily"), (ScheduleKind.EveryDays, "everyDays"),
        (ScheduleKind.Weekdays, "weekdays"), (ScheduleKind.EveryWeeks, "everyWeeks"), (ScheduleKind.Monthly, "monthly"),
        (ScheduleKind.Once, "once"), (ScheduleKind.Cron, "cron"), (ScheduleKind.Manual, "manual"),
    ];

    private static readonly (ApprovalMode Mode, string Name)[] ApprovalNames =
    [
        (ApprovalMode.Inherit, "inherit"), (ApprovalMode.Default, "default"),
        (ApprovalMode.AcceptEdits, "acceptEdits"), (ApprovalMode.Auto, "auto"),
    ];

    /// <summary><c>‹appDataFolder›\ClaudeCockpit\tasks.json</c> (Roaming, neben <c>config.json</c>).</summary>
    public static string DefaultPath(string appDataFolder)
    {
        ArgumentNullException.ThrowIfNull(appDataFolder);
        return Path.Combine(appDataFolder, "ClaudeCockpit", FileName);
    }

    /// <summary>Die Aufgaben aus <paramref name="path"/>, ohne Mutex; fehlt die Datei → leer und lesbar.</summary>
    public static AutoTaskFile Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Load(path).ToFile();
    }

    /// <summary>
    /// Liest die Aufgaben unter dem Mutex <see cref="MutexName"/>, wendet <paramref name="change"/> an, schreibt sie und
    /// liefert den neuen Inhalt; null, wenn der Mutex nicht binnen <paramref name="mutexWait"/> frei wird, die Datei
    /// ganz unlesbar ist oder nicht geschrieben werden kann. Synchron (Mutex an den Thread gebunden).
    /// </summary>
    public static AutoTaskFile? Update(
        string path, Func<IReadOnlyList<AutoTask>, IReadOnlyList<AutoTask>> change, TimeSpan mutexWait) =>
        Update(path, change, mutexWait, MutexName);

    /// <summary>Wie die öffentliche Überladung, aber unter dem Mutex <paramref name="mutexName"/> (nur Tests).</summary>
    internal static AutoTaskFile? Update(
        string path, Func<IReadOnlyList<AutoTask>, IReadOnlyList<AutoTask>> change, TimeSpan mutexWait,
        string mutexName) =>
        Update(path, change, mutexWait, mutexName, out _);

    /// <summary>Wie die Überladung mit <paramref name="mutexName"/>; <paramref name="tooLarge"/> = der neue Inhalt wäre über
    /// <see cref="MaxBytes"/>. Nur bei Ergebnis null
    /// gesetzt.</summary>
    internal static AutoTaskFile? Update(
        string path, Func<IReadOnlyList<AutoTask>, IReadOnlyList<AutoTask>> change, TimeSpan mutexWait,
        string mutexName, out bool tooLarge)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(mutexName);
        AutoTaskFile? result = null;
        var large = false;
        WithMutex(mutexName, mutexWait, () =>
        {
            var loaded = Load(path);
            if (loaded.Unreadable) return;
            var updated = change(loaded.Tasks);
            ArgumentNullException.ThrowIfNull(updated, nameof(change));
            if (ReferenceEquals(updated, loaded.Tasks) || updated.SequenceEqual(loaded.Tasks))
            {
                result = loaded.ToFile();   // nichts geändert → nicht schreiben
                return;
            }
            var bytes = Serialize(updated, loaded.KeptEntries);
            if (bytes.Length > MaxBytes)
            {
                large = true;
                return;
            }
            if (loaded.Raw is null || !loaded.Raw.AsSpan().SequenceEqual(bytes))
            {
                if (!TryWriteAtomic(path, bytes)) return;
            }
            result = Parse(bytes, bytes).ToFile();
        });
        tooLarge = large && result is null;
        return result;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Lesen

    /// <summary>Gelesene Datei: Bytes (null = fehlt), lesbare Aufgaben, Warnungen, ganz unlesbar, unlesbare Einträge
    /// als JSON-Text.</summary>
    private sealed record Loaded(byte[]? Raw, IReadOnlyList<AutoTask> Tasks, IReadOnlyList<string> Warnings, bool Unreadable,
                                 IReadOnlyList<string> KeptEntries)
    {
        public AutoTaskFile ToFile() => new(Tasks, Warnings, Unreadable);
    }

    private static Loaded Whole(byte[]? raw, string warning) => new(raw, [], [warning], true, []);

    private static Loaded Load(string path)
    {
        byte[] raw;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes)
                return Whole(null, "Die Aufgaben-Datei ist größer als 1 MiB; sie wird nicht verändert.");
            raw = new byte[stream.Length];
            stream.ReadExactly(raw);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new Loaded(null, [], [], false, []);
        }
        catch (Exception e) when (IsFileError(e))
        {
            return Whole(null, "Die Aufgaben-Datei lässt sich nicht lesen (gesperrt oder kein Zugriff); sie wird nicht verändert.");
        }
        return Parse(raw, raw);
    }

    private static Loaded Parse(byte[] raw, ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(Utf8Bom)) bytes = bytes[Utf8Bom.Length..];
        if (!IsUtf8(bytes))
            return Whole(raw, "Die Aufgaben-Datei ist kein gültiges UTF-8; sie wird nicht verändert.");

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(bytes.ToArray(), DocumentOptions);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)   // Letzteres: Schlüssel mit einzelnem Ersatzzeichen
        {
            return Whole(raw, "Die Aufgaben-Datei ist kein gültiges JSON; sie wird nicht verändert.");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Whole(raw, "Die Aufgaben-Datei hat eine unbekannte Form; sie wird nicht verändert.");
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var number) || number != FormatVersion)
                return Whole(raw, "Die Aufgaben-Datei hat eine unbekannte Version; sie wird nicht verändert.");
            if (!root.TryGetProperty("tasks", out var items) || items.ValueKind != JsonValueKind.Array)
                return Whole(raw, "Die Aufgaben-Datei hat eine unbekannte Form; sie wird nicht verändert.");

            var tasks = new List<AutoTask>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var warnings = new List<string>();
            var kept = new List<string>();
            var index = 0;
            foreach (var item in items.EnumerateArray())
            {
                index++;
                string? reason;
                try
                {
                    var task = ParseTask(item, out var beforeDropped, out var proposalDropped);
                    reason = ids.Add(task.Id) ? null : "Die Kennung kommt doppelt vor.";
                    if (reason is null)
                    {
                        tasks.Add(task);
                        // nur, wenn die Aufgabe übernommen wird; fester Satz, nie ein Inhalt.
                        if (beforeDropped)
                            warnings.Add($"Eintrag {index} der Aufgaben-Datei: Der gemerkte Stand vor Claudes Änderung wurde übergangen (unlesbar oder ohne „bitte prüfen“).");   // de: Protokoll
                        if (proposalDropped)
                            warnings.Add($"Eintrag {index} der Aufgaben-Datei: Die von Claude vorgeschlagenen Werkzeuge wurden übergangen (unlesbar oder ohne „bitte prüfen“).");   // de: Protokoll
                    }
                }
                catch (EntryException e)
                {
                    reason = e.Message;
                }
                catch (InvalidOperationException)
                {
                    reason = "Ein Text ist ungültig.";   // z. B. ein einzelnes Ersatzzeichen (\ud800)
                }
                if (reason is null) continue;
                warnings.Add($"Eintrag {index} der Aufgaben-Datei ist unlesbar und bleibt unverändert: {ShortReason(reason)}");
                kept.Add(item.GetRawText());
            }
            return new Loaded(raw, tasks.ToArray(), warnings.ToArray(), false, kept.ToArray());
        }
    }

    /// <summary>Grund für die Warnung: Steuerzeichen durch Leerzeichen ersetzt, höchstens <see cref="ReasonMax"/> Zeichen
    /// (sonst mit „…“ gekürzt) – die Sätze von Takt und Cron zitieren Teile der Eingabe.</summary>
    private static string ShortReason(string reason)
    {
        var clean = string.Create(reason.Length, reason, static (span, text) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = char.IsControl(text[i]) ? ' ' : text[i];
        });
        return clean.Length <= ReasonMax ? clean : clean[..(ReasonMax - 1)] + "…";
    }

    private static bool IsUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            StrictUtf8.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Grund, warum ein Eintrag unlesbar ist (deutscher Satz ohne Inhalte der Aufgabe).</summary>
    private sealed class EntryException(string reason) : Exception(reason);

    private static AutoTask ParseTask(JsonElement item, out bool beforeDropped, out bool proposalDropped)
    {
        beforeDropped = false;
        proposalDropped = false;
        if (item.ValueKind != JsonValueKind.Object) throw new EntryException("Der Eintrag ist kein Objekt.");

        var id = Text(Required(item, "id"), "id");
        if (!AutoTask.IsValidId(id)) throw new EntryException("„id“ ist keine Kennung aus 8 Hex-Zeichen.");
        var createdAt = Time(Required(item, "createdAt"), "createdAt");
        var allowed = Required(item, "allowedTools");
        if (allowed.ValueKind != JsonValueKind.Array) throw new EntryException("„allowedTools“ ist keine Liste.");
        var (claudeChangedAt, needsReview) = ParseMarks(item);

        var task = new AutoTask(
            id,
            Text(Required(item, "name"), "name"),
            Text(Required(item, "prompt"), "prompt"),
            Text(Required(item, "folder"), "folder"),
            ParseSchedule(Required(item, "schedule")),
            Optional(item, "model") is { } model ? Text(model, "model") : null,
            Optional(item, "effort") is { } effort ? Text(effort, "effort") : null,
            Approval(Required(item, "approval")),
            allowed.EnumerateArray().Select(t => Text(t, "allowedTools")).ToArray(),
            Optional(item, "maxBudgetUsd") is { } budget ? Decimal(budget, "maxBudgetUsd") : null,
            Int(Required(item, "maxMinutes"), "maxMinutes"),
            Bool(Required(item, "toastOnDone"), "toastOnDone"),
            Bool(Required(item, "active"), "active"),
            createdAt,
            Optional(item, "activeSince") is { } since ? Time(since, "activeSince") : createdAt,
            Optional(item, "lastScheduledRun") is { } last ? Time(last, "lastScheduledRun") : null)
        {
            ClaudeChangedAt = claudeChangedAt,
            NeedsReview = needsReview,
        };

        // Vorstand: nachsichtig – fehlt oder null = keiner; ein kaputter wird übergangen, der Eintrag bleibt lesbar.
        if (Optional(item, "beforeClaude") is { } rawBefore)
        {
            if (TryParseBefore(rawBefore, task) is { } before) task = task with { BeforeClaude = before };
            else beforeDropped = true;
        }
        // Vorschlag: nachsichtig wie der Vorstand; ein kaputter wird übergangen.
        if (Optional(item, "proposedTools") is { } rawProposal)
        {
            if (TryParseProposal(rawProposal, task) is { } proposal) task = task with { ProposedTools = proposal };
            else proposalDropped = true;
        }
        return task;
    }

    /// <summary>Sechs Felder des Vorstands, die <see cref="AutoTask.Validate"/> prüft.</summary>
    private static readonly string[] BeforeFields = ["name", "prompt", "schedule", "model", "effort", "maxMinutes"];

    /// <summary>Liest <c>beforeClaude</c> nachsichtig: null bei jedem Fehler, nie eine Ausnahme.
    /// Der Vorstand gilt nur bei „bitte prüfen“ (Invariante) und nur, wenn er die Prüfung der sechs Felder besteht.</summary>
    private static AutoTaskBeforeClaude? TryParseBefore(JsonElement value, AutoTask task)
    {
        if (!task.NeedsReview) return null;
        try
        {
            if (value.ValueKind != JsonValueKind.Object) return null;
            var before = new AutoTaskBeforeClaude(
                Text(Required(value, "name"), "name"),
                Text(Required(value, "prompt"), "prompt"),
                ParseSchedule(Required(value, "schedule")),
                Optional(value, "model") is { } model ? Text(model, "model") : null,
                Optional(value, "effort") is { } effort ? Text(effort, "effort") : null,
                Int(Required(value, "maxMinutes"), "maxMinutes"),
                Bool(Required(value, "toastOnDone"), "toastOnDone"),
                Bool(Required(value, "active"), "active"));
            var errors = before.ApplyTo(task).Validate();
            return BeforeFields.Any(errors.ContainsKey) ? null : before;
        }
        catch (EntryException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;   // z. B. ein einzelnes Ersatzzeichen (\ud800) in einem Text
        }
    }

    /// <summary>Liest <c>proposedTools</c> nachsichtig (Regeln im Kopf): null bei jedem Fehler, nie eine Ausnahme. Gilt nur bei
    /// „bitte prüfen“, als nicht leere Liste von Zeichenketten, je Regel ohne <see cref="AutoTask.ProposedRuleError"/>, zusammen mit
    /// den erlaubten höchstens <see cref="AutoTask.MaxRules"/>; Doppel (ordinal) fallen still weg.</summary>
    private static string[]? TryParseProposal(JsonElement value, AutoTask task)
    {
        if (!task.NeedsReview) return null;
        try
        {
            if (value.ValueKind != JsonValueKind.Array) return null;
            var rules = new List<string>();
            foreach (var element in value.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.String) return null;
                var rule = Text(element, "proposedTools");
                if (AutoTask.ProposedRuleError(rule) is not null) return null;
                if (!rules.Contains(rule, StringComparer.Ordinal)) rules.Add(rule);
                if (rules.Count > AutoTask.MaxRules) return null;
            }
            if (rules.Count == 0 || task.AllowedTools.Count + rules.Count > AutoTask.MaxRules) return null;
            return rules.ToArray();
        }
        catch (EntryException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Wert von <c>changedBy</c> beim Vermerk „von Claude“.</summary>
    private const string ClaudeAuthor = "claude";

    /// <summary>Vermerke „von Claude“ und „bitte prüfen“. Regeln im Kopf der Datei.</summary>
    private static (DateTimeOffset? ClaudeChangedAt, bool NeedsReview) ParseMarks(JsonElement item)
    {
        var changedAt = Optional(item, "changedAt");
        DateTimeOffset? claudeChangedAt = null;
        if (Optional(item, "changedBy") is { } changedBy)
        {
            if (!string.Equals(Text(changedBy, "changedBy"), ClaudeAuthor, StringComparison.Ordinal))
                throw Wrong("changedBy", "nicht „claude“");
            claudeChangedAt = changedAt is { } at ? Time(at, "changedAt") : throw new EntryException("„changedBy“ ohne „changedAt“.");
        }
        else if (changedAt is not null)
        {
            throw new EntryException("„changedAt“ ohne „changedBy“.");
        }

        var needsReview = Optional(item, "needsReview") is { } review && Bool(review, "needsReview");
        if (needsReview && claudeChangedAt is null)
            throw new EntryException("„needsReview“ ohne „changedBy“.");
        return (claudeChangedAt, needsReview);
    }

    private static AutoTaskSchedule ParseSchedule(JsonElement value)
    {
        var schedule = ReadSchedule(value);
        if (schedule.Validate() is { } problem) throw new EntryException("Takt ungültig: " + problem);
        return schedule;
    }

    /// <summary>Takt nur nach seiner Form gelesen (ohne <see cref="AutoTaskSchedule.Validate"/>): für die Datei über
    /// <see cref="ParseSchedule"/>, für den Entwurf des Fensters direkt.</summary>
    private static AutoTaskSchedule ReadSchedule(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new EntryException("„schedule“ ist kein Objekt.");
        var kindText = Text(Required(value, "kind"), "schedule.kind");
        var kind = KindNames.FirstOrDefault(k => k.Name == kindText);
        if (kind.Name is null) throw new EntryException("„schedule.kind“ ist keine bekannte Takt-Art.");

        var schedule = new AutoTaskSchedule(
            kind.Kind,
            Optional(value, "interval") is { } interval ? Int(interval, "schedule.interval") : 1,
            Optional(value, "times") is { } times ? ListOf(times, "schedule.times", t => ClockTime(t, "schedule.times")) : null,
            Optional(value, "startDate") is { } startDate ? Date(startDate, "schedule.startDate") : null,
            Optional(value, "startTime") is { } startTime ? ClockTime(startTime, "schedule.startTime") : null,
            Optional(value, "days") is { } days ? ListOf(days, "schedule.days", Weekday) : null,
            Optional(value, "dayOfMonth") is { } dayOfMonth ? Int(dayOfMonth, "schedule.dayOfMonth") : null,
            Optional(value, "onceAt") is { } onceAt ? LocalTime(onceAt, "schedule.onceAt") : null,
            Optional(value, "cron") is { } cron ? Text(cron, "schedule.cron") : null);
        return schedule;
    }

    private static JsonElement Required(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null
            ? value
            : throw new EntryException($"„{key}“ fehlt.");

    private static JsonElement? Optional(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    private static EntryException Wrong(string key, string what) => new($"„{key}“ ist {what}.");

    private static string Text(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Wrong(key, "kein Text");

    private static int Int(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : throw Wrong(key, "keine ganze Zahl");

    private static decimal Decimal(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) ? number : throw Wrong(key, "keine Zahl");

    private static bool Bool(JsonElement value, string key) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw Wrong(key, "weder true noch false"),
    };

    private static T[] ListOf<T>(JsonElement value, string key, Func<JsonElement, T> item) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(item).ToArray() : throw Wrong(key, "keine Liste");

    private static DayOfWeek Weekday(JsonElement value) =>
        Int(value, "schedule.days") is var day and >= 0 and <= 6 ? (DayOfWeek)day : throw Wrong("schedule.days", "kein Wochentag 0–6");

    private static ApprovalMode Approval(JsonElement value)
    {
        var text = Text(value, "approval");
        var entry = ApprovalNames.FirstOrDefault(a => a.Name == text);
        return entry.Name is not null ? entry.Mode : throw Wrong("approval", "kein bekannter Freigabemodus");
    }

    private static DateTimeOffset Time(JsonElement value, string key)
    {
        if (!TryParseTime(Text(value, key), out var time)) throw Wrong(key, "kein Zeitpunkt mit Offset");
        return InYears(time.Year) ? time : throw Wrong(key, "außerhalb der Jahre 2000–9000");
    }

    private static DateOnly Date(JsonElement value, string key)
    {
        if (!DateOnly.TryParseExact(Text(value, key), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw Wrong(key, "kein Datum JJJJ-MM-TT");
        return InYears(date.Year) ? date : throw Wrong(key, "außerhalb der Jahre 2000–9000");
    }

    private static readonly string[] ClockFormats = ["HH:mm", "HH:mm:ss", "HH:mm:ss.FFFFFFF"];

    private static TimeOnly ClockTime(JsonElement value, string key) =>
        TimeOnly.TryParseExact(Text(value, key), ClockFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : throw Wrong(key, "keine Uhrzeit hh:mm");

    private static readonly string[] LocalFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];

    private static DateTime LocalTime(JsonElement value, string key)
    {
        if (!DateTime.TryParseExact(Text(value, key), LocalFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw Wrong(key, "kein Zeitpunkt JJJJ-MM-TTThh:mm");
        return InYears(time.Year) ? DateTime.SpecifyKind(time, DateTimeKind.Unspecified) : throw Wrong(key, "außerhalb der Jahre 2000–9000");
    }

    private static bool InYears(int year) => year is >= 2000 and <= 9000;

    // ---------------------------------------------------------------------------------------------------------------
    // Zeitpunkte (auch run.json)

    private static readonly string[] TimeFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mmzzz"];

    /// <summary>Zeitpunkt als ISO 8601 mit Offset, Bruchteile nur, wenn vorhanden („2026-11-17T09:00:00+01:00“).</summary>
    internal static string FormatTime(DateTimeOffset time) =>
        time.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);

    /// <summary>ISO 8601 mit Offset oder „Z“; ohne Offset → false.</summary>
    internal static bool TryParseTime(string text, out DateTimeOffset time)
    {
        if (text.EndsWith('Z')) text = text[..^1] + "+00:00";
        return DateTimeOffset.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Schreiben

    private static byte[] Serialize(IReadOnlyList<AutoTask> tasks, IReadOnlyList<string> keptEntries)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            writer.WriteStartArray("tasks");
            foreach (var task in tasks)
            {
                ArgumentNullException.ThrowIfNull(task, nameof(tasks));
                WriteTask(writer, task, withBeforeClaude: true);
            }
            foreach (var entry in keptEntries)
                writer.WriteRawValue(entry);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Eine Aufgabe als JSON-Objekt in der Form von tasks.json. <paramref name="more"/> schreibt weitere Schlüssel vor
    /// dem Ende des Objekts; die Datei selbst ruft es ohne. <paramref name="withBeforeClaude"/>: den Vorstand
    /// schreiben – nur die Datei; <c>get_task</c> ruft ohne und zeigt ihn nicht.</summary>
    internal static void WriteTask(Utf8JsonWriter writer, AutoTask task, Action<Utf8JsonWriter>? more = null, bool withBeforeClaude = false)
    {
        writer.WriteStartObject();
        writer.WriteString("id", task.Id);
        writer.WriteString("name", task.Name);
        writer.WriteString("prompt", task.Prompt);
        writer.WriteString("folder", task.Folder);
        writer.WritePropertyName("schedule");
        if (task.Schedule is null) writer.WriteNullValue();
        else WriteSchedule(writer, task.Schedule);
        writer.WriteString("model", task.Model);
        writer.WriteString("effort", task.Effort);
        writer.WriteString("approval", ApprovalNames.Single(a => a.Mode == task.Approval).Name);
        writer.WriteStartArray("allowedTools");
        foreach (var rule in task.AllowedTools) writer.WriteStringValue(rule);
        writer.WriteEndArray();
        if (task.MaxBudgetUsd is { } budget) writer.WriteNumber("maxBudgetUsd", budget);
        else writer.WriteNull("maxBudgetUsd");
        writer.WriteNumber("maxMinutes", task.MaxMinutes);
        writer.WriteBoolean("toastOnDone", task.ToastOnDone);
        writer.WriteBoolean("active", task.Active);
        writer.WriteString("createdAt", FormatTime(task.CreatedAt));
        writer.WriteString("activeSince", FormatTime(task.ActiveSince));
        if (task.LastScheduledRun is { } last) writer.WriteString("lastScheduledRun", FormatTime(last));
        else writer.WriteNull("lastScheduledRun");
        if (task.ClaudeChangedAt is { } changed)
        {
            writer.WriteString("changedBy", ClaudeAuthor);
            writer.WriteString("changedAt", FormatTime(changed));
        }
        if (task.NeedsReview) writer.WriteBoolean("needsReview", true);
        if (withBeforeClaude && task.BeforeClaude is { } before)
        {
            writer.WriteStartObject("beforeClaude");
            writer.WriteString("name", before.Name);
            writer.WriteString("prompt", before.Prompt);
            writer.WritePropertyName("schedule");
            WriteSchedule(writer, before.Schedule);
            writer.WriteString("model", before.Model);
            writer.WriteString("effort", before.Effort);
            writer.WriteNumber("maxMinutes", before.MaxMinutes);
            writer.WriteBoolean("toastOnDone", before.ToastOnDone);
            writer.WriteBoolean("active", before.Active);
            writer.WriteEndObject();
        }
        // Vorschlag: unabhängig von withBeforeClaude (get_task zeigt ihn), nur wenn nicht leer.
        if (task.ProposedTools.Count > 0)
        {
            writer.WriteStartArray("proposedTools");
            foreach (var rule in task.ProposedTools) writer.WriteStringValue(rule);
            writer.WriteEndArray();
        }
        more?.Invoke(writer);
        writer.WriteEndObject();
    }

    private static void WriteSchedule(Utf8JsonWriter writer, AutoTaskSchedule schedule)
    {
        writer.WriteStartObject();
        writer.WriteString("kind", KindNames.Single(k => k.Kind == schedule.Kind).Name);
        writer.WriteNumber("interval", schedule.Interval);
        if (schedule.Times is { } times)
        {
            writer.WriteStartArray("times");
            foreach (var time in times) writer.WriteStringValue(FormatClock(time));
            writer.WriteEndArray();
        }
        if (schedule.StartDate is { } startDate)
            writer.WriteString("startDate", startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (schedule.StartTime is { } startTime) writer.WriteString("startTime", FormatClock(startTime));
        if (schedule.Days is { } days)
        {
            writer.WriteStartArray("days");
            foreach (var day in days) writer.WriteNumberValue((int)day);
            writer.WriteEndArray();
        }
        if (schedule.DayOfMonth is { } dayOfMonth) writer.WriteNumber("dayOfMonth", dayOfMonth);
        if (schedule.OnceAt is { } onceAt) writer.WriteString("onceAt", FormatOnceAt(onceAt));
        if (schedule.Cron is { } cron) writer.WriteString("cron", cron);
        writer.WriteEndObject();
    }

    /// <summary>„2026-11-20T15:00“ (Ortszeit ohne Zone); Sekunden nur, wenn der Zeitpunkt nicht auf die volle Minute fällt
    /// (wie <see cref="FormatClock"/>). Auch für die Ansicht des Fensters (AutoTaskView).</summary>
    private static string FormatOnceAt(DateTime onceAt) => onceAt.ToString(
        onceAt.Ticks % TimeSpan.TicksPerMinute == 0 ? "yyyy-MM-dd'T'HH:mm" : "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
        CultureInfo.InvariantCulture);

    /// <summary>„15:00“; nur eine Uhrzeit, die nicht auf die volle Minute fällt, bekommt Sekunden (wird beim Lesen dann
    /// als ungültiger Takt erkannt statt still gerundet).</summary>
    private static string FormatClock(TimeOnly time) =>
        time.ToString(time.Ticks % TimeSpan.TicksPerMinute == 0 ? "HH:mm" : "HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    /// <summary>Schreibt <paramref name="bytes"/> atomar nach <paramref name="path"/> (Regeln im Kopf); wirft bei einem
    /// Datei-Fehler, die temporäre Datei ist dann gelöscht.</summary>
    internal static void WriteAtomic(string path, ReadOnlySpan<byte> bytes)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, path, overwrite: true);
                    return;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < MoveRetries)
                {
                    Thread.Sleep(MoveRetryDelay);   // Virenscanner, Editor oder Indexdienst halten die Datei kurz
                }
            }
        }
        catch (Exception e) when (IsFileError(e))
        {
            TryDelete(tmp);
            throw;
        }
    }

    private static bool TryWriteAtomic(string path, ReadOnlySpan<byte> bytes)
    {
        try
        {
            WriteAtomic(path, bytes);
            return true;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return false;
        }
    }

    /// <summary>Liest höchstens <see cref="MaxBytes"/> aus <paramref name="path"/> (FileShare.ReadWrite | Delete); fehlt,
    /// nicht lesbar oder zu groß → null. Für run.json.</summary>
    internal static byte[]? ReadSmallFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes) return null;
            var buffer = new byte[stream.Length];
            stream.ReadExactly(buffer);
            return buffer;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return null;
        }
    }

    /// <summary>Gültiges UTF-8 (eine BOM wird überlesen) als JSON-Dokument nach <see cref="DocumentOptions"/>; sonst null.
    /// Für run.json.</summary>
    internal static JsonDocument? ParseDocument(byte[] raw)
    {
        ReadOnlySpan<byte> bytes = raw;
        if (bytes.StartsWith(Utf8Bom)) bytes = bytes[Utf8Bom.Length..];
        if (!IsUtf8(bytes)) return null;
        try
        {
            return JsonDocument.Parse(bytes.ToArray(), DocumentOptions);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)   // Letzteres: Schlüssel mit einzelnem Ersatzzeichen
        {
            return null;
        }
    }

    internal static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or System.Security.SecurityException;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (IsFileError(e))
        {
            // bleibt liegen; der nächste Lauf legt einen neuen Namen an
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Mutex

    /// <summary>Führt <paramref name="locked"/> unter dem Mutex aus (höchstens <paramref name="wait"/>; verlassen =
    /// erworben; Freigabe auf demselben Thread). Mutex nicht erhalten oder nicht zu öffnen: nichts.</summary>
    internal static void WithMutex(string name, TimeSpan wait, Action locked)
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, name);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return;
        }

        using (mutex)
        {
            bool owned;
            try
            {
                owned = mutex.WaitOne(wait);
            }
            catch (AbandonedMutexException)
            {
                owned = true;   // ein Cockpit endete, während es die Datei schrieb; der Mutex gehört jetzt diesem Thread
            }
            if (!owned) return;
            try
            {
                locked();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
    }
}
