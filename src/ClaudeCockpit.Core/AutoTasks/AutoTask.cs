// AutoTask.cs – Eine automatische Aufgabe: Felder, Grenzen, Prüfung, Kennung, Pausieren/Fortsetzen und Speichern
// Stand: 2026-12-16
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Freigabemodus eines Laufs: <see cref="Inherit"/> = kein <c>--permission-mode</c>, es gilt
/// <c>defaultMode</c> des Nutzers; sonst <c>default</c>, <c>acceptEdits</c> oder <c>auto</c>.</summary>
public enum ApprovalMode { Inherit, Default, AcceptEdits, Auto }

/// <summary>Eine automatische Aufgabe. Regeln im Kopf der Datei.</summary>
public sealed partial record AutoTask(
    string Id,
    string Name,
    string Prompt,
    string Folder,
    AutoTaskSchedule Schedule,
    string? Model,
    string? Effort,
    ApprovalMode Approval,
    IReadOnlyList<string> AllowedTools,
    decimal? MaxBudgetUsd,
    int MaxMinutes,
    bool ToastOnDone,
    bool Active,
    DateTimeOffset CreatedAt,
    DateTimeOffset ActiveSince,
    DateTimeOffset? LastScheduledRun)
{
    /// <summary>Höchstlänge des Namens.</summary>
    public const int NameMax = 80;

    /// <summary>Höchstlänge des Auftrags.</summary>
    public const int PromptMax = 8000;

    /// <summary>Kleinste Höchstdauer in Minuten.</summary>
    public const int MinMaxMinutes = 5;

    /// <summary>Größte Höchstdauer in Minuten.</summary>
    public const int MaxMaxMinutes = 240;

    /// <summary>Höchstdauer einer neuen Aufgabe in Minuten.</summary>
    public const int DefaultMaxMinutes = 30;

    /// <summary>Länge der Kennung in Hex-Zeichen.</summary>
    public const int IdLength = 8;

    /// <summary>Höchstzahl der Regeln bei „Erlaubte Werkzeuge“.</summary>
    public const int MaxRules = 100;

    /// <summary>Höchstlänge einer Regel.</summary>
    public const int MaxRuleChars = 500;

    /// <summary>Wörter, die weder eine Regel noch Modell oder Effort enthalten dürfen. Dieselbe Liste prüft <c>AutoTaskLaunch.Create</c> für alle Argumente außer dem Auftrag.</summary>
    internal static readonly string[] ForbiddenWords = ["bypassPermissions", "dangerously-skip-permissions", "--settings", "--bare"];

    private const string NeverPassed = "das gibt das Cockpit nie an Claude weiter";

    /// <summary>Regeln für <c>--allowedTools</c>. Gespeichert als <see cref="ValueList"/>.</summary>
    public IReadOnlyList<string> AllowedTools { get; init => field = new ValueList(value ?? throw new ArgumentNullException(nameof(AllowedTools))); } =
        new ValueList(AllowedTools ?? throw new ArgumentNullException(nameof(AllowedTools)));

    /// <summary>Vermerk „von Claude“: wann Claude die Aufgabe über den MCP-Server zuletzt angelegt oder
    /// geändert hat; null = kein Vermerk. In <c>tasks.json</c> als <c>changedBy</c> „claude“ und <c>changedAt</c>. Außerhalb
    /// der Positionsliste (kein Umbau der Aufrufe); zählt zur Gleichheit. Regeln im Kopf der Datei.</summary>
    public DateTimeOffset? ClaudeChangedAt { get; init; }

    /// <summary>Vermerk „von Claude geändert – bitte prüfen“: Claude hat den Auftrag einer
    /// Aufgabe mit Rechten geändert. Der Ausführer startet sie nie; nur „Fortsetzen“ mit dem gezeigten Stand oder Speichern
    /// im Fenster entfernt ihn. Invariante: gesetzt ⇒ <see cref="ClaudeChangedAt"/> gesetzt.</summary>
    public bool NeedsReview { get; init; }

    /// <summary>Stand vor Claudes Änderung: nur beim Übergang zu „bitte prüfen“ gesetzt, in
    /// <c>tasks.json</c> als <c>beforeClaude</c>. Außerhalb der Positionsliste, zählt zur Gleichheit. Invariante:
    /// gesetzt ⇒ <see cref="NeedsReview"/>.</summary>
    public AutoTaskBeforeClaude? BeforeClaude { get; init; }

    /// <summary>Von Claude vorgeschlagene erlaubte Werkzeuge: wirken nie; erst die Übernahme durch
    /// den Nutzer in der Prüfung macht sie zu <see cref="AllowedTools"/>. In <c>tasks.json</c> als <c>proposedTools</c> (nur wenn
    /// nicht leer). Außerhalb der Positionsliste, gespeichert als <see cref="ValueList"/> (zählt zur Gleichheit), Standard leer.
    /// Invariante: nicht leer ⇒ <see cref="NeedsReview"/>.</summary>
    public IReadOnlyList<string> ProposedTools { get; init => field = new ValueList(value ?? throw new ArgumentNullException(nameof(ProposedTools))); } =
        new ValueList([]);

    /// <summary>Hat Rechte: Freigabemodus nicht „Nur erlaubte Werkzeuge“ (<see cref="ApprovalMode.Default"/>)
    /// oder mindestens eine Regel. <see cref="ApprovalMode.Inherit"/> zählt, die Kostengrenze nicht (sie begrenzt nur).
    /// Berechnet, ohne Feld – zählt nicht zur Gleichheit.</summary>
    public bool HasRights => Approval != ApprovalMode.Default || AllowedTools.Count > 0;

    /// <summary>Neue Kennung: 8 zufällige Hex-Zeichen in Kleinbuchstaben.</summary>
    public static string NewId() => RandomNumberGenerator.GetHexString(IdLength, lowercase: true);

    /// <summary>Genau 8 Hex-Zeichen in Kleinbuchstaben (die Form von <see cref="NewId"/>).</summary>
    public static bool IsValidId(string? id) =>
        id is { Length: IdLength } && !id.AsSpan().ContainsAnyExcept("0123456789abcdef");

    /// <summary>Fehler je Feld (Feldname → deutscher Satz); leer = gültig. Regeln im Kopf der Datei.</summary>
    public IReadOnlyDictionary<string, string> Validate()
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(Name))
            errors["name"] = "Der Name fehlt.";
        else if (Name.Length > NameMax)
            errors["name"] = $"Der Name darf höchstens {NameMax} Zeichen haben.";
        else if (HasControl(Name, allowText: false))
            errors["name"] = "Der Name darf keine Steuerzeichen enthalten.";

        if (string.IsNullOrWhiteSpace(Prompt))
            errors["prompt"] = "Der Auftrag fehlt.";
        else if (Prompt.Length > PromptMax)
            errors["prompt"] = $"Der Auftrag darf höchstens {PromptMax} Zeichen haben.";
        else if (Prompt.StartsWith('-'))
            errors["prompt"] = "Der Auftrag darf nicht mit „-“ beginnen – Claude hielte ihn sonst für eine Option.";
        else if (!Prompt.Trim().Any(char.IsWhiteSpace))
            errors["prompt"] = "Der Auftrag braucht mindestens zwei Wörter (ein einzelnes Wort könnte Claude als eigenen Befehl verstehen).";
        else if (HasControl(Prompt, allowText: true))
            errors["prompt"] = "Der Auftrag darf außer Tabulator und Zeilenumbruch keine Steuerzeichen enthalten.";

        if (string.IsNullOrWhiteSpace(Folder))
            errors["folder"] = "Der Ordner fehlt.";
        else if (HasControl(Folder, allowText: false))
            errors["folder"] = "Der Ordner darf keine Steuerzeichen enthalten.";
        else if (UrlPolicy.CheckLocalPath(Folder) is null)
            errors["folder"] = @"Der Ordner muss ein lokaler Pfad mit Laufwerksbuchstaben sein (z. B. C:\Projekte\Beispiel).";

        if (Schedule is null)
            errors["schedule"] = "Der Takt fehlt.";
        else if (Schedule.Validate() is { } scheduleError)
            errors["schedule"] = scheduleError;

        if (AllowedTools.Count > MaxRules)
            errors["allowedTools"] = $"Höchstens {MaxRules} Regeln.";   // derselbe Satz wie im Formular (AutoTaskStore.Draft)
        else foreach (var rule in AllowedTools)
        {
            if (RuleError(rule) is { } ruleError)
            {
                errors["allowedTools"] = ruleError;
                break;
            }
        }

        if (Model is not null && !SafeValue().IsMatch(Model))
            errors["model"] = "Das Modell darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).";
        else if (ForbiddenWordIn(Model) is { } modelWord)
            errors["model"] = $"Das Modell darf „{modelWord}“ nicht enthalten – {NeverPassed}.";
        if (Effort is not null && !SafeValue().IsMatch(Effort))
            errors["effort"] = "Der Effort darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).";
        else if (ForbiddenWordIn(Effort) is { } effortWord)
            errors["effort"] = $"Der Effort darf „{effortWord}“ nicht enthalten – {NeverPassed}.";

        if (MaxBudgetUsd is { } budget && budget <= 0)
            errors["maxBudgetUsd"] = "Die Höchstkosten müssen größer als 0 sein (leer = keine Grenze).";

        if (MaxMinutes is < MinMaxMinutes or > MaxMaxMinutes)
            errors["maxMinutes"] = $"Die Höchstdauer muss zwischen {MinMaxMinutes} und {MaxMaxMinutes} Minuten liegen.";

        return errors;
    }

    /// <summary>Erlaubte Zeichen für Modell und Effort; die Werte der CLI ändern sich, daher kein Katalog.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:\[\]-]{0,63}\z")]
    private static partial Regex SafeValue();

    /// <summary>Würde <c>Validate</c> diesen Wert für Modell bzw. Effort annehmen (AutoTaskSuggestions)?</summary>
    public static bool IsSafeValue(string value) => SafeValue().IsMatch(value);

    /// <summary>Der Satz, den <see cref="Validate"/> für diese eine Regel unter <c>allowedTools</c> setzt (leer, zu lang, „-“ am
    /// Anfang, Steuerzeichen, Komma, Leerraum außerhalb von Klammern, verbotenes Wort); sonst null. Sätze unverändert.</summary>
    public static string? RuleError(string rule)
    {
        if (string.IsNullOrWhiteSpace(rule)) return "Eine Regel bei „Erlaubte Werkzeuge“ ist leer.";
        if (rule.Length > MaxRuleChars) return $"Eine Regel darf höchstens {MaxRuleChars} Zeichen haben.";
        if (rule.StartsWith('-'))
            return $"Die Regel „{Short(rule)}“ darf nicht mit „-“ beginnen – Claude hielte sie sonst für eine Option.";
        if (HasControl(rule, allowText: false)) return "Eine Regel bei „Erlaubte Werkzeuge“ enthält Steuerzeichen.";
        if (rule.Contains(','))
            return $"Die Regel „{Short(rule)}“ enthält ein Komma – alle Regeln gehen durch Kommas getrennt an Claude, deshalb geht das nicht.";
        if (HasSpaceOutsideParentheses(rule))
            return $"Die Regel „{Short(rule)}“ enthält Leerraum außerhalb von Klammern – Claude machte daraus mehrere Regeln, deshalb geht das nicht.";
        if (ForbiddenWordIn(rule) is { } word) return $"Die Regel „{Short(rule)}“ enthält „{word}“ – {NeverPassed}.";
        return null;
    }

    /// <summary>Prüfung einer von Claude vorgeschlagenen Regel: <see cref="RuleError"/> plus
    /// Steuerzeichen der Schreibrichtung.</summary>
    public static string? ProposedRuleError(string rule) =>
        RuleError(rule) ?? (HasBidiControl(rule) ? "Eine vorgeschlagene Regel enthält Steuerzeichen der Schreibrichtung." : null);

    /// <summary>Steuerzeichen der Schreibrichtung (U+202A–U+202E, U+2066–U+2069); Richtungsmarken U+200E/U+200F ordnen nichts
    /// um und zählen nicht. Verschoben aus <c>McpTaskEdits</c>.</summary>
    internal static bool HasBidiControl(string text) =>
        text.Any(c => c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'));

    /// <summary>Enthält Steuerzeichen (NUL eingeschlossen); mit <paramref name="allowText"/> sind Tab, CR und LF erlaubt.</summary>
    private static bool HasControl(string text, bool allowText) =>
        text.Any(c => char.IsControl(c) && !(allowText && c is '\t' or '\r' or '\n'));

    /// <summary>Leerraum außerhalb von Klammern: „Read Bash“ wären zwei Regeln, „Bash(git log *)“ eine.</summary>
    private static bool HasSpaceOutsideParentheses(string rule)
    {
        var depth = 0;
        foreach (var c in rule)
        {
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (depth == 0 && char.IsWhiteSpace(c)) return true;
        }
        return false;
    }

    /// <summary>Das erste Wort aus <see cref="ForbiddenWords"/>, das <paramref name="value"/> enthält (ohne Groß/Klein), sonst
    /// null.</summary>
    internal static string? ForbiddenWordIn(string? value) =>
        value is null ? null : ForbiddenWords.FirstOrDefault(w => value.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Für Fehlertexte: höchstens 60 Zeichen.</summary>
    private static string Short(string text) => text.Length <= 60 ? text : text[..59] + "…";

    /// <summary>Pausieren (<paramref name="active"/> = false) oder Fortsetzen; beim Fortsetzen einer pausierten
    /// Aufgabe zählen Termine erst ab <paramref name="now"/>. Schon im gewünschten Zustand: unverändert. Die Vermerke
    /// bleiben (sie setzt der Aufrufer, <see cref="AutoTaskEdits.SetActive"/>).</summary>
    public AutoTask WithActive(bool active, DateTimeOffset now)
    {
        if (active == Active) return this;
        return active ? this with { Active = true, ActiveSince = now } : this with { Active = false };
    }

    /// <summary>Die Aufgabe, wie sie gespeichert wird: <paramref name="edited"/> aus dem Formular, ergänzt um die
    /// Felder, die nur das Cockpit setzt. Die Vermerke kommen von <paramref name="edited"/>. Regeln im Kopf der Datei.</summary>
    public static AutoTask ForSave(AutoTask? previous, AutoTask edited, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(edited);
        if (previous is null)
            return edited with { Id = NewId(), CreatedAt = now, ActiveSince = now, LastScheduledRun = null };

        var restart = !Equals(edited.Schedule, previous.Schedule) || (edited.Active && !previous.Active);
        return edited with
        {
            Id = previous.Id,
            CreatedAt = previous.CreatedAt,
            LastScheduledRun = previous.LastScheduledRun,
            ActiveSince = restart ? now : previous.ActiveSince,
        };
    }
}
