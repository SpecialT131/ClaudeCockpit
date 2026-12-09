// SettingsMerge.cs – führt eine --settings-Angabe des Nutzers mit den Cockpit-Hooks zu einer Sitzungsdatei zusammen
// Zweck: Claude nimmt nur die letzte --settings-Angabe. Steht die Option in den
//        Nutzer-Argumenten, liest das Cockpit ihren Wert nur (Datei oder JSON-Text), hängt seine Hook-Gruppen
//        an die hooks des Nutzers an und ersetzt beim Start genau diese eine Angabe durch die Sitzungsdatei;
//        alle übrigen Argumente bleiben Zeichen für Zeichen gleich. Ist der Wert nicht zusammenführbar oder schaltet er alle Hooks ab (disableAllHooks),
//        startet Claude mit den Argumenten unverändert, und die App zeigt den Hinweis.
//        statusLine: Hat das Cockpit eine (Weiterleiter), bleibt das Objekt des Nutzers, nur type und command
//        kommen vom Cockpit; ReadUserSettings liest die Einstellungen des Nutzers nur.
//        Reine Funktion: Das Lesen der Datei kommt als Delegat herein (die App übergibt ReadFile).
// Stand: 2026-11-25
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Hooks;

/// <summary>Ergebnis des Lesens der Datei des Nutzers: <see cref="Text"/> = Inhalt, sonst <see cref="Error"/> =
/// deutscher Grund (fehlt, zu groß, kein Zugriff, nicht lesbar). Einen gesperrten Pfad meldet
/// <see cref="SettingsMerge.Plan"/> selbst, ohne zu lesen.</summary>
public sealed record SettingsFileRead(string? Text, string? Error);

/// <summary>
/// Plan für den Start: <see cref="SettingsJson"/> = Inhalt der Sitzungsdatei (null = ohne Cockpit-Hooks starten),
/// <see cref="HooksActive"/> = die Cockpit-Hooks wirken, <see cref="Warning"/> = Hinweis für das Fenster (nennt den
/// Wert des Nutzers, gehört deshalb nicht ins Protokoll). Ein Plan stammt immer aus <see cref="SettingsMerge.Plan"/>:
/// <see cref="ArgsWith"/> verlässt sich darauf, dass die internen Angaben (Argumente, Index, Form) zu
/// <see cref="SettingsJson"/> passen; von Hand zusammengesetzte Pläne sind nicht vorgesehen.
/// </summary>
public sealed record SettingsPlan(string? SettingsJson, bool HooksActive, string? Warning)
{
    /// <summary>Die Nutzer-Argumente, wie Claude sie ohne Cockpit bekäme.</summary>
    internal IReadOnlyList<string> UserArgs { get; init; } = [];

    /// <summary>Index des Arguments mit dem Wert der letzten Angabe; −1 = keine Angabe, voranstellen.</summary>
    internal int ValueIndex { get; init; } = -1;

    /// <summary>Die letzte Angabe hat die Form <c>--settings=&lt;wert&gt;</c> (ein Argument).</summary>
    internal bool EqualsForm { get; init; }

    /// <summary>
    /// Nutzer-Argumente mit der Sitzungsdatei: ohne <see cref="SettingsJson"/> unverändert; sonst ersetzt der Pfad
    /// den Wert der letzten Angabe in ihrer Form, ohne Angabe steht <c>--settings &lt;pfad&gt;</c> vorn. Alle anderen
    /// Argumente bleiben Zeichen für Zeichen gleich.
    /// Mit <paramref name="mcpConfigPath"/> steht zusätzlich
    /// <c>--mcp-config &lt;pfad&gt;</c> <b>unmittelbar vor</b> dem <c>--settings</c> des Cockpits: ohne Angabe des Nutzers
    /// vorn, sonst vor der ersetzten Angabe (getrennte Form bei <see cref="ValueIndex"/> − 1, <c>=</c>-Form bei
    /// <see cref="ValueIndex"/>). Claudes <c>--mcp-config</c> nimmt mehrere Werte und verschluckt alles bis zur nächsten
    /// Option; so folgt dem Pfad immer das <c>--settings</c> des Cockpits, und kein Nutzer-Argument (etwa ein Auftrag am
    /// Ende) wird zum Wert. Ohne <see cref="SettingsJson"/> kein <c>--mcp-config</c> (kein Anker). Der Pfad muss voll
    /// qualifiziert sein (nie leer, nie wie eine Option), sonst <see cref="ArgumentException"/>.
    /// </summary>
    public IReadOnlyList<string> ArgsWith(string sessionSettingsPath, string? mcpConfigPath = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionSettingsPath);
        if (mcpConfigPath is not null && !Path.IsPathFullyQualified(mcpConfigPath))
            throw new ArgumentException("Der Pfad von mcp.json muss voll qualifiziert sein.", nameof(mcpConfigPath));
        if (SettingsJson is null) return [.. UserArgs];

        var args = new List<string>(UserArgs);
        int optionIndex;
        if (ValueIndex < 0)
        {
            args.InsertRange(0, ["--settings", sessionSettingsPath]);
            optionIndex = 0;
        }
        else
        {
            args[ValueIndex] = EqualsForm ? SettingsMerge.Option + "=" + sessionSettingsPath : sessionSettingsPath;
            optionIndex = EqualsForm ? ValueIndex : ValueIndex - 1;
        }
        if (mcpConfigPath is not null) args.InsertRange(optionIndex, [SettingsMerge.McpConfigOption, mcpConfigPath]);
        return [.. args];
    }
}

public static class SettingsMerge
{
    /// <summary>Größte Datei, die Claude mit <c>--settings</c> annimmt (Doku <i>cli-reference</i>: „no larger than
    /// 2 MiB“); gilt für die Datei des Nutzers und für die zusammengeführte Sitzungsdatei.</summary>
    public const int MaxSettingsFileBytes = 2 * 1024 * 1024;

    internal const string Option = "--settings";
    private const string OptionWithValue = Option + "=";

    /// <summary>Claudes Schalter für MCP-Server aus Dateien.</summary>
    internal const string McpConfigOption = "--mcp-config";

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Plant die Sitzungsdatei. <paramref name="readFile"/> bekommt nur einen Pfad, der die Pfadregel bestanden hat
    /// (<see cref="UrlPolicy.CheckLocalPath"/>, absolut und normalisiert). <paramref name="cockpitSettings"/> wird nie
    /// verändert. Wirft bei keinem Inhalt des Nutzers.
    /// </summary>
    public static SettingsPlan Plan(IReadOnlyList<string> claudeArgs, JsonObject cockpitSettings, string workingDirectory,
                                    Func<string, SettingsFileRead> readFile)
    {
        ArgumentNullException.ThrowIfNull(claudeArgs);
        ArgumentNullException.ThrowIfNull(cockpitSettings);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(readFile);
        var cockpitHooks = cockpitSettings["hooks"] as JsonObject
                           ?? throw new ArgumentException("Die Cockpit-Einstellungen brauchen ein Objekt „hooks“.", nameof(cockpitSettings));

        string[] args = [.. claudeArgs];

        // (1) Letzte Angabe vor dem ersten „--“ suchen.
        var (found, valueIndex, equalsForm) = Locate(args);

        // (2) Keine Angabe: die Cockpit-Einstellungen allein, vorangestellt.
        if (!found) return new SettingsPlan(cockpitSettings.ToJsonString(HookSettingsBuilder.WriteOptions), true, null) { UserArgs = args };

        SettingsPlan Unchanged(string warning) => new(null, false, warning) { UserArgs = args };
        SettingsPlan NotMergeable(string reason) => Unchanged(
            $"Die Einstellungen aus --settings ließen sich nicht übernehmen ({reason}). Claude startet mit den Argumenten " +
            "unverändert, ohne Cockpit-Hooks; die Agenten-Anzeige bleibt leer.");

        // (3) Wert lesen: JSON-Text oder Pfad.
        var (text, readError) = ReadValue(args, valueIndex, equalsForm, workingDirectory, readFile);
        if (text is null) return NotMergeable(readError!);
        // (4) Zusammenführen, (5) schreiben.
        string json;
        try
        {
            if (JsonNode.Parse(text, null, ReadOptions) is not JsonObject user) return NotMergeable("kein JSON-Objekt");

            if (user.TryGetPropertyValue("disableAllHooks", out var disable) && disable is JsonValue flag &&
                flag.GetValueKind() == JsonValueKind.True)
            {
                return Unchanged("Die Einstellungen aus --settings schalten alle Hooks ab (disableAllHooks). Claude startet " +
                                 "damit unverändert, ohne Agenten-Anzeige.");
            }

            JsonObject userHooks;
            if (!user.TryGetPropertyValue("hooks", out var hooksNode))
            {
                userHooks = new JsonObject();
                user["hooks"] = userHooks;
            }
            else if (hooksNode is JsonObject existing)
            {
                userHooks = existing;
            }
            else
            {
                return NotMergeable("„hooks“ ist kein Objekt");
            }

            foreach (var (evt, cockpitGroups) in cockpitHooks)
            {
                if (!userHooks.TryGetPropertyValue(evt, out var userGroupsNode))
                {
                    userHooks[evt] = cockpitGroups?.DeepClone();
                    continue;
                }
                if (userGroupsNode is not JsonArray userGroups) return NotMergeable($"„hooks.{evt}“ ist keine Liste");
                if (cockpitGroups is not JsonArray groups) continue;
                foreach (var group in groups) userGroups.Add(group?.DeepClone());
            }

            // statusLine: Claude führt sie feldweise zusammen; das Objekt des Nutzers bleibt, nur type und
            // command kommen vom Cockpit (z. B. padding und refreshInterval bleiben). Ist sie beim Nutzer kein Objekt,
            // gilt die des Cockpits ganz.
            if (cockpitSettings["statusLine"] is JsonObject cockpitStatus)
            {
                if (user["statusLine"] is JsonObject userStatus)
                {
                    foreach (var key in new[] { "type", "command" })
                    {
                        if (cockpitStatus.TryGetPropertyValue(key, out var v)) userStatus[key] = v?.DeepClone();
                    }
                }
                else
                {
                    user["statusLine"] = cockpitStatus.DeepClone();
                }
            }

            if (cockpitSettings["viewMode"] is { } cockpitView && !user.ContainsKey("viewMode"))
                user["viewMode"] = cockpitView.DeepClone();

            json = user.ToJsonString(HookSettingsBuilder.WriteOptions);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return NotMergeable("nicht lesbar");
        }

        // Claude nähme eine größere Sitzungsdatei nicht an und startete gar nicht. Der Standard-Encoder schreibt nur
        // ASCII (alles andere als \uXXXX); die Zählung in UTF-8 gilt trotzdem für jede Kodierung beim Schreiben.
        if (Encoding.UTF8.GetByteCount(json) > MaxSettingsFileBytes)
            return NotMergeable("die zusammengeführte Datei wäre größer als 2 MiB");

        return new SettingsPlan(json, true, null) { UserArgs = args, ValueIndex = valueIndex, EqualsForm = equalsForm };
    }

    /// <summary>
    /// Die letzte <c>--settings</c>-Angabe des Nutzers als Objekt (Datei oder JSON-Text, nur lesend, dieselben Regeln wie
    /// <see cref="Plan"/>: letzte Angabe vor „--“, Pfadregel, Kommentare und Kommas am Ende erlaubt); null ohne Angabe oder
    /// wenn der Wert nicht lesbar oder kein JSON-Objekt ist. Wirft nie. Für die Statuszeile des Nutzers.
    /// </summary>
    public static JsonObject? ReadUserSettings(IReadOnlyList<string> claudeArgs, string workingDirectory,
                                               Func<string, SettingsFileRead> readFile)
    {
        ArgumentNullException.ThrowIfNull(claudeArgs);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(readFile);
        string[] args = [.. claudeArgs];
        var (found, valueIndex, equalsForm) = Locate(args);
        if (!found) return null;
        var (text, _) = ReadValue(args, valueIndex, equalsForm, workingDirectory, readFile);
        if (text is null) return null;
        try
        {
            if (JsonNode.Parse(text, null, ReadOptions) is not JsonObject user) return null;
            // JsonNode füllt Objekte erst beim Zugriff: doppelte Schlüssel oder ein einzelnes Surrogat würfen sonst erst beim
            // Aufrufer. Deshalb hier vollständig durchlaufen; bei einer Ausnahme gilt der Wert als nicht lesbar.
            ClaudeCockpit.Core.Usage.StatusLineSources.Materialize(user);
            return user;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Sucht die letzte Angabe vor dem ersten „--“: gefunden, Index des Wert-Arguments (−1 = keiner), Form mit „=“.</summary>
    private static (bool Found, int ValueIndex, bool EqualsForm) Locate(string[] args)
    {
        var found = false;
        var valueIndex = -1;
        var equalsForm = false;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--") break;
            if (arg == Option)
            {
                found = true;
                equalsForm = false;
                valueIndex = i + 1 < args.Length ? i + 1 : -1;
                i++; // Das Wert-Argument ist keine weitere Angabe, auch wenn es mit „-“ beginnt.
            }
            else if (arg.StartsWith(OptionWithValue, StringComparison.Ordinal))
            {
                found = true;
                equalsForm = true;
                valueIndex = i;
            }
        }
        return (found, valueIndex, equalsForm);
    }

    /// <summary>Text der Einstellungen aus dem Wert der Angabe (JSON-Text oder gelesene Datei); sonst null mit deutschem Grund.</summary>
    private static (string? Text, string? Error) ReadValue(string[] args, int valueIndex, bool equalsForm, string workingDirectory,
                                                          Func<string, SettingsFileRead> readFile)
    {
        var value = valueIndex < 0 ? "" : equalsForm ? args[valueIndex][OptionWithValue.Length..] : args[valueIndex];
        if (value.Length == 0) return (null, "--settings ohne Wert");

        // JSON-Text wie bei Claude 2.1.306 nur, wenn der gekürzte Wert mit „{“ beginnt und mit „}“ endet;
        // sonst ein Pfad, auch wenn er mit „{“ beginnt (z. B. „{x}.json“).
        var trimmed = value.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}')) return (value, null);

        var candidate = Path.IsPathRooted(value) ? value : Path.Combine(workingDirectory, value);
        if (UrlPolicy.CheckLocalPath(candidate) is not { } checkedPath) return (null, $"Pfad nicht erlaubt: {value}");

        var read = readFile(checkedPath);
        if (read.Error is not null || read.Text is null) return (null, read.Error ?? $"nicht lesbar: {checkedPath}");
        return (read.Text, null);
    }
    /// <summary>
    /// Liest die <c>--settings</c>-Datei des Nutzers, nur lesend und ohne sie zu sperren (<c>FileShare.ReadWrite |
    /// FileShare.Delete</c>), höchstens <see cref="MaxSettingsFileBytes"/>; UTF-8, eine BOM (UTF-8, UTF-16) wird
    /// erkannt und entfernt. Wirft nie; Fehler als deutscher Grund mit Pfad.
    /// </summary>
    public static SettingsFileRead ReadFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxSettingsFileBytes) return TooLarge(path);

            // Höchstens eine Grenze plus ein Byte lesen: Wächst die Datei nach der Längenprüfung, fällt es hier auf.
            var buffer = new byte[Math.Min(stream.Length, MaxSettingsFileBytes) + 1];
            var total = 0;
            int n;
            while (total < buffer.Length && (n = stream.Read(buffer, total, buffer.Length - total)) > 0) total += n;
            if (total > MaxSettingsFileBytes) return TooLarge(path);

            using var reader = new StreamReader(new MemoryStream(buffer, 0, total), new UTF8Encoding(false),
                                                detectEncodingFromByteOrderMarks: true);
            return new SettingsFileRead(reader.ReadToEnd(), null);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SettingsFileRead(null, $"Datei fehlt: {path}");
        }
        catch (UnauthorizedAccessException)
        {
            return new SettingsFileRead(null, $"kein Zugriff: {path}");
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        {
            return new SettingsFileRead(null, $"nicht lesbar: {path}");
        }
    }

    private static SettingsFileRead TooLarge(string path) => new(null, $"Datei größer als 2 MiB: {path}");
}
