// EditorCatalog.cs – Voreinstellungen der Editoren, Ersetzung der Platzhalter und die Entscheidung, welches Programm eine
//                    Datei öffnet
// Zweck: Die eine Tabelle der Editoren (Programm, Argumentvorlage, URL-Protokoll, bekannte Ordner) für die Erkennung und den
//        Start in der App, dazu die reinen Regeln des Starts. Rein: kein Dateisystem, keine Registry, kein Prozess – ob die
//        .exe existiert, prüft FileActions (App), erkannt werden Editoren in Platform/EditorDiscovery.cs (App).
// Stand: 2026-10-26
using System.Globalization;
using System.Text;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Editors;

/// <summary>Eine Voreinstellung von <c>editor.preset</c>: Programmnamen (für App Paths und den Namen in <c>editor.path</c>),
/// Argumentvorlage (je Element genau ein Argument), registrierte URL-Protokolle (nur für die Suche der <c>.exe</c>) und
/// bekannte Pfade (mit <c>%LOCALAPPDATA%</c> usw.; ein <c>*</c>-Abschnitt steht für einen Unterordner).</summary>
public sealed record EditorPreset(string Id, string DisplayName, IReadOnlyList<string> ExeNames, IReadOnlyList<string> Args,
    IReadOnlyList<string> ProtocolSchemes, IReadOnlyList<string> KnownPaths);

/// <summary>Ein erkannter Editor: Kennung der Voreinstellung, Anzeigename und geprüfter Pfad der <c>.exe</c>.</summary>
public sealed record DetectedEditor(string PresetId, string DisplayName, string ExePath);

/// <summary>Die Einstellungen <c>editor.preset</c>, <c>editor.path</c>, <c>editor.args</c>, <c>editor.allowScriptLauncher</c>.</summary>
public sealed record EditorSettings(string Preset, string? Path, IReadOnlyList<string>? Args, bool AllowScriptLauncher);

/// <summary>Programm und fertige Argumentliste (jedes Element ein Argument; die Befehlszeile baut die App mit
/// <c>WindowsCommandLine.Quote</c>).</summary>
public sealed record EditorLaunch(string Exe, IReadOnlyList<string> Args);

/// <summary>Ergebnis von <see cref="EditorCatalog.ResolveProgramPath"/>: das Programm für <see cref="EditorSettings.Path"/>
/// (null = keins) und ob ein angegebenes Programm fehlt.</summary>
public sealed record ResolvedProgram(string? Path, bool Missing);

/// <summary>Ergebnis von <see cref="EditorCatalog.Decide"/>.</summary>
public abstract record EditorDecision;

/// <summary>Diesen Editor starten.</summary>
public sealed record LaunchEditor(EditorLaunch Launch) : EditorDecision;

/// <summary>Mehrere erkannt, keiner festgelegt: „Öffnen mit …“ fragen.</summary>
public sealed record AskEditor(IReadOnlyList<DetectedEditor> Choices) : EditorDecision;

/// <summary>Kein Editor erkannt: Notepad, geprüft nach denselben Regeln wie jedes Programm (Decide, Schritt 5);
/// <see cref="Launch"/> null = Notepad besteht sie nicht. Ist es null oder fehlt die Datei, zeigt die App die Datei im
/// Explorer.</summary>
public sealed record FallbackNotepad(EditorLaunch? Launch) : EditorDecision;

/// <summary>Nicht starten; <see cref="Reason"/> ist ein Hinweis aus <see cref="HostTexts"/>.</summary>
public sealed record EditorRefused(string Reason) : EditorDecision;   // Skript-Starter ohne Erlaubnis, Zeichen % ^ & ! " < > | \r \n

public static class EditorCatalog
{
    private const string FileToken = "{file}", LineToken = "{line}", ColumnToken = "{column}";
    private static readonly string[] VsCodeArgs = ["-r", "-g", "{file}:{line}:{column}"];
    private static readonly string[] FileOnly = ["{file}"];

    /// <summary>Die zehn Voreinstellungen in der Reihenfolge von <c>CockpitConfig.EditorPresetValues</c> (ohne <c>auto</c> und
    /// <c>custom</c>; Referenz A.1); unveränderlich.</summary>
    public static IReadOnlyList<EditorPreset> Presets { get; } = Array.AsReadOnly(new[]
    {
        Preset("vscode", "Visual Studio Code", ["Code.exe"], VsCodeArgs, ["vscode"],
            [@"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe", @"%ProgramFiles%\Microsoft VS Code\Code.exe"]),
        Preset("vscode-insiders", "Visual Studio Code – Insiders", ["Code - Insiders.exe"], VsCodeArgs, ["vscode-insiders"],
            [@"%LOCALAPPDATA%\Programs\Microsoft VS Code Insiders\Code - Insiders.exe",
             @"%ProgramFiles%\Microsoft VS Code Insiders\Code - Insiders.exe"]),
        Preset("cursor", "Cursor", ["Cursor.exe"], VsCodeArgs, ["cursor"], [@"%LOCALAPPDATA%\Programs\cursor\Cursor.exe"]),
        Preset("windsurf", "Windsurf", ["Windsurf.exe"], VsCodeArgs, [], [@"%LOCALAPPDATA%\Programs\Windsurf\Windsurf.exe"]),
        Preset("jetbrains", "JetBrains-IDE", ["idea64.exe", "pycharm64.exe", "rider64.exe", "webstorm64.exe"],
            ["--line", "{line}", "--column", "{column}", "{file}"], [],
            [@"%ProgramFiles%\JetBrains\*\bin\idea64.exe", @"%ProgramFiles%\JetBrains\*\bin\pycharm64.exe",
             @"%ProgramFiles%\JetBrains\*\bin\rider64.exe", @"%ProgramFiles%\JetBrains\*\bin\webstorm64.exe"]),
        Preset("visualstudio", "Visual Studio", ["devenv.exe"], ["/Edit", "{file}"], [], []),   // nur App Paths; ohne Zeile
        Preset("notepadpp", "Notepad++", ["notepad++.exe"], ["-n{line}", "-c{column}", "{file}"], [],
            [@"%ProgramFiles%\Notepad++\notepad++.exe", @"%ProgramFiles(x86)%\Notepad++\notepad++.exe"]),
        Preset("sublime", "Sublime Text", ["subl.exe", "sublime_text.exe"], ["{file}:{line}:{column}"], [],
            [@"%ProgramFiles%\Sublime Text\subl.exe"]),
        Preset("zed", "Zed", ["zed.exe"], ["{file}:{line}:{column}"], [], [@"%LOCALAPPDATA%\Programs\Zed\zed.exe"]),
        Preset("notepad", "Editor (Windows)", ["notepad.exe"], FileOnly, [], [@"%SystemRoot%\System32\notepad.exe"]),
    });

    /// <summary>Bekannte Starter im Ordner <c>bin</c> → ihre <c>.exe</c> relativ zu diesem Ordner (Referenz A.3/A.6:
    /// <c>code.cmd</c> ruft <c>"%~dp0..\Code.exe"</c>; Cursor und Windsurf sind **Annahmen**, siehe Kopf).</summary>
    private static readonly (string Cmd, string Exe)[] CmdLaunchers =
    [
        ("code.cmd", @"..\Code.exe"),
        ("code-insiders.cmd", @"..\Code - Insiders.exe"),
        ("windsurf.cmd", @"..\Windsurf.exe"),
        ("cursor.cmd", @"..\..\..\Cursor.exe"),
    ];

    /// <summary>Platzhalter je Element ersetzen: ein Durchgang von links, <c>{file}</c>, <c>{line}</c>, <c>{column}</c>
    /// (genaue Schreibweise), andere Klammern wörtlich; <paramref name="line"/>/<paramref name="column"/> unter 1 → 1.</summary>
    public static IReadOnlyList<string> Substitute(IReadOnlyList<string> template, string file, int line, int column)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(file);
        var l = Math.Max(1, line).ToString(CultureInfo.InvariantCulture);
        var c = Math.Max(1, column).ToString(CultureInfo.InvariantCulture);

        var result = new string[template.Count];
        var sb = new StringBuilder();
        for (var i = 0; i < template.Count; i++)
        {
            var item = template[i];
            sb.Clear();
            for (var k = 0; k < item.Length;)
            {
                if (item[k] == '{')
                {
                    if (string.CompareOrdinal(item, k, FileToken, 0, FileToken.Length) == 0) { sb.Append(file); k += FileToken.Length; continue; }
                    if (string.CompareOrdinal(item, k, LineToken, 0, LineToken.Length) == 0) { sb.Append(l); k += LineToken.Length; continue; }
                    if (string.CompareOrdinal(item, k, ColumnToken, 0, ColumnToken.Length) == 0) { sb.Append(c); k += ColumnToken.Length; continue; }
                }
                sb.Append(item[k]);
                k++;
            }
            result[i] = sb.ToString();
        }
        return Array.AsReadOnly(result);
    }

    /// <summary>
    /// Programm aus dem Befehl eines URL-Protokolls (<c>HKCR\&lt;schema&gt;\shell\open\command</c>): getrimmt; beginnt er
    /// mit <c>"</c>, bis zum nächsten <c>"</c> (fehlt es: null), sonst bis zum ersten <c>.exe</c> (ohne
    /// Groß-/Kleinschreibung), dem das Ende, Leerraum oder <c>"</c> folgt. Dann die Pfadregel und Endung <c>.exe</c> Pflicht;
    /// sonst null. Umgebungsvariablen löst die App vorher auf (der Wert kommt schon aufgelöst aus der Registry).
    /// </summary>
    public static string? ExeFromProtocolCommand(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var s = command.Trim();
        string candidate;
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            if (end < 0) return null;
            candidate = s[1..end];
        }
        else
        {
            var at = -1;
            for (var i = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i >= 0;
                 i = s.IndexOf(".exe", i + 1, StringComparison.OrdinalIgnoreCase))
            {
                var after = i + 4;
                if (after == s.Length || char.IsWhiteSpace(s[after]) || s[after] == '"') { at = after; break; }
            }
            if (at < 0) return null;
            candidate = s[..at];
        }
        return UrlPolicy.CheckLocalPath(candidate) is { } exe && IsExe(exe) ? exe : null;
    }

    /// <summary>Bekannter Starter (<c>code.cmd</c>, <c>code-insiders.cmd</c>, <c>windsurf.cmd</c>, <c>cursor.cmd</c>; ohne
    /// Groß-/Kleinschreibung) in einem Ordner <c>bin</c> → Pfad seiner <c>.exe</c> nach der Pfadregel; sonst null. Prüft nicht,
    /// ob die <c>.exe</c> existiert (macht die App).</summary>
    public static string? ExeFromCmdLauncher(string cmdPath)
    {
        ArgumentNullException.ThrowIfNull(cmdPath);
        if (UrlPolicy.CheckLocalPath(cmdPath) is not { } cmd) return null;
        var dir = Path.GetDirectoryName(cmd);
        if (dir is null || !string.Equals(Path.GetFileName(dir), "bin", StringComparison.OrdinalIgnoreCase)) return null;
        var name = Path.GetFileName(cmd);
        foreach (var (launcher, exe) in CmdLaunchers)
        {
            if (string.Equals(name, launcher, StringComparison.OrdinalIgnoreCase))
                return UrlPolicy.CheckLocalPath(Path.Join(dir, exe)) is { } resolved && IsExe(resolved) ? resolved : null;
        }
        return null;
    }

    /// <summary><c>.cmd</c>, <c>.bat</c> oder <c>.ps1</c> (ohne Groß-/Kleinschreibung): ein Skript-Starter. Die App
    /// startet ihn ohne eigenes Konsolenfenster.</summary>
    public static bool IsScriptLauncher(string exePath) => IsBatch(exePath) || HasExtension(exePath, ".ps1");

    /// <summary>Zeichen, die <c>cmd.exe</c> auch in Anführungszeichen auswertet oder die eine Befehlszeile trennen:
    /// <c>% ^ &amp; ! " &lt; &gt; |</c>, CR, LF (BatBadBut, Referenz A.4).</summary>
    public static bool HasBatchMetaChars(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.AsSpan().IndexOfAny("%^&!\"<>|\r\n") >= 0;
    }

    /// <summary>Welches Programm die Datei öffnet (Reihenfolge im Kopf). <paramref name="checkedFile"/> ist der geprüfte
    /// Pfad (<c>SessionPaths.CheckFilePath</c> in der App); <paramref name="notepadPath"/> der Pfad von Notepad.</summary>
    public static EditorDecision Decide(EditorSettings settings, IReadOnlyList<DetectedEditor> detected,
        string checkedFile, int line, int column, string notepadPath)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(detected);
        ArgumentNullException.ThrowIfNull(notepadPath);

        // (0) Nur ein Laufwerkspfad wird {file}: So kann kein Name als Schalter („-…“, „/…“) beim Editor ankommen.
        if (UrlPolicy.CheckLocalPath(checkedFile) is not { } file) return new EditorRefused(HostTexts.PathDenied);
        var path = string.IsNullOrWhiteSpace(settings.Path) ? null : settings.Path;

        // (1) Eigener Editor.
        if (settings.Preset == "custom")
        {
            if (path is null) return new EditorRefused(HostTexts.EditorCustomWithoutPath);
            var template = settings.Args ?? FileOnly;
            if (!template.Any(a => a.Contains(FileToken, StringComparison.Ordinal)))
                return new EditorRefused(HostTexts.EditorArgsWithoutFile);
            return Launch(path, template, settings, file, line, column);
        }

        // (2) Gewählte Voreinstellung; nicht gefunden → weiter wie auto (ohne editor.path).
        if (Find(settings.Preset) is { } preset)
        {
            var exe = path ?? (preset.Id == "notepad"
                ? notepadPath
                : detected.FirstOrDefault(d => d.PresetId == preset.Id)?.ExePath);
            if (exe is not null) return Launch(exe, preset.Args, settings, file, line, column);
        }
        // (3) auto mit editor.path: Argumente nach dem Namen der .exe.
        else if (path is not null)
        {
            return Launch(path, Find(PresetForExe(path) ?? "")?.Args ?? FileOnly, settings, file, line, column);
        }

        // (4) Erkennung. Auch Notepad geht durch (5): gestartet wird der normalisierte Wert; lehnt (5) ab, gilt Notepad als
        // fehlend (FallbackNotepad ohne Launch, die App zeigt die Datei im Explorer).
        return detected.Count switch
        {
            0 => new FallbackNotepad(Launch(notepadPath, FileOnly, settings, file, line, column) is LaunchEditor { Launch: var notepad }
                ? notepad
                : null),
            1 => Launch(detected[0].ExePath, Find(detected[0].PresetId)?.Args ?? FileOnly, settings, file, line, column),
            _ => new AskEditor(detected),
        };
    }

    /// <summary>(5) Regeln für das Programm; dann die fertige Argumentliste. Besteht das Programm die Pfadregel nicht, ist
    /// der Grund <see cref="HostTexts.EditorPathDenied"/> (<see cref="HostTexts.PathDenied"/> gilt nur der Datei).</summary>
    private static EditorDecision Launch(string program, IReadOnlyList<string> template, EditorSettings settings,
        string file, int line, int column)
    {
        if (UrlPolicy.CheckLocalPath(program) is not { } exe) return new EditorRefused(HostTexts.EditorPathDenied);
        if (HasExtension(exe, ".ps1")) return new EditorRefused(HostTexts.EditorPs1Refused);
        if (IsBatch(exe))
        {
            if (!settings.AllowScriptLauncher) return new EditorRefused(HostTexts.EditorScriptRefused);
            if (HasBatchMetaChars(file)) return new EditorRefused(HostTexts.EditorBatchChars);
        }
        else if (!IsExe(exe))
        {
            return new EditorRefused(HostTexts.EditorNotExe);
        }
        return new LaunchEditor(new EditorLaunch(exe, Substitute(template, file, line, column)));
    }

    /// <summary>Kennung der ersten Voreinstellung, deren <see cref="EditorPreset.ExeNames"/> den Dateinamen von
    /// <paramref name="exePath"/> enthält (ohne Groß-/Kleinschreibung); sonst null. Rein, ohne Pfadregel.</summary>
    public static string? PresetForExe(string exePath)
    {
        ArgumentNullException.ThrowIfNull(exePath);
        var name = Path.GetFileName(exePath);
        return Presets.FirstOrDefault(p => p.ExeNames.Contains(name, StringComparer.OrdinalIgnoreCase))?.Id;
    }

    /// <summary>
    /// Bereitet ein angegebenes Programm (<c>editor.path</c>, Wahl aus „Anderes Programm …“) für <see cref="Decide"/> vor
    /// (Kopf, „Regeln“): leer → (null, false); sperrt die Pfadregel den Pfad, bleibt er unverändert stehen (Decide lehnt ihn
    /// mit <see cref="HostTexts.EditorPathDenied"/> ab) und <paramref name="fileExists"/> wird nicht gefragt; ein bekannter
    /// Starter (<see cref="ExeFromCmdLauncher"/>) wird zu seiner <c>.exe</c>, wenn es sie gibt; sonst der normalisierte
    /// Pfad, wenn es ihn gibt, und (null, true), wenn er fehlt. <paramref name="fileExists"/> fragt das Dateisystem (App,
    /// nie auf dem UI-Thread).
    /// </summary>
    public static ResolvedProgram ResolveProgramPath(string? configured, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);
        if (string.IsNullOrWhiteSpace(configured)) return new ResolvedProgram(null, false);
        if (UrlPolicy.CheckLocalPath(configured) is not { } program) return new ResolvedProgram(configured, false);
        if (IsBatch(program) && ExeFromCmdLauncher(program) is { } exe && fileExists(exe)) return new ResolvedProgram(exe, false);
        return fileExists(program) ? new ResolvedProgram(program, false) : new ResolvedProgram(null, true);
    }

    /// <summary>Ob die App bei fehlendem Programm aus <c>editor.path</c> den Hinweis <see cref="HostTexts.EditorPathMissing"/>
    /// („… das Cockpit sucht selbst einen“) zeigt: nur wenn <see cref="ResolvedProgram.Missing"/> und nicht <c>custom</c> –
    /// dort sucht <see cref="Decide"/> nie und lehnt allein mit <see cref="HostTexts.EditorCustomWithoutPath"/> ab.</summary>
    public static bool ShouldReportMissingPath(string preset, ResolvedProgram program)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(program);
        return program.Missing && preset != "custom";
    }

    /// <summary>Voreinstellung mit dieser Kennung (genaue Schreibweise wie <c>editor.preset</c>); <c>auto</c>, <c>custom</c>
    /// und Unbekanntes → null.</summary>
    private static EditorPreset? Find(string id) => Presets.FirstOrDefault(p => p.Id == id);

    private static bool IsExe(string path) => HasExtension(path, ".exe");

    private static bool IsBatch(string path) => HasExtension(path, ".cmd") || HasExtension(path, ".bat");

    private static bool HasExtension(string path, string extension)
    {
        ArgumentNullException.ThrowIfNull(path);
        return string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase);
    }

    private static EditorPreset Preset(string id, string name, string[] exeNames, string[] args, string[] schemes, string[] knownPaths) =>
        new(id, name, Array.AsReadOnly(exeNames), Array.AsReadOnly(args), Array.AsReadOnly(schemes), Array.AsReadOnly(knownPaths));
}
