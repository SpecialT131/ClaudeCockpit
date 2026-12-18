// HandoffArguments.cs – Argumente für die Übergabe an einen neuen Cockpit-Prozess und Wahl des Zielordners
// Stand: 2026-12-17
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Windowing;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Launch;

public static partial class HandoffArguments
{
    /// <summary>Claude-Argument für „Fortsetzen“.</summary>
    public const string ContinueArgument = "--continue";

    /// <summary>Claude-Argument für „Im Gespräch fortsetzen“ eines Laufs, gefolgt von
    /// der Sitzungskennung.</summary>
    public const string ResumeArgument = "--resume";

    /// <summary>Claude-Argument für „⇢ Anhängen“ an eine laufende Hintergrund-Sitzung, gefolgt von
    /// der Kurzkennung.</summary>
    public const string AttachArgument = "attach";

    /// <summary>Argumente des neuen Cockpits (Kopf): <paramref name="folder"/> vollständig, <paramref name="current"/> die
    /// Optionen des laufenden Cockpits (nur die Prüf-Optionen gehen mit); <paramref name="resumeSessionId"/> = Sitzung
    /// eines Laufs für „--resume ‹id›“ statt „--continue“ (nur in GUID-Form, <see cref="IsSessionId"/>, und nie zusammen
    /// mit <paramref name="continueSession"/>, sonst <see cref="ArgumentException"/>).</summary>
    public static IReadOnlyList<string> Build(string folder, bool continueSession, LaunchOptions current, string? resumeSessionId = null, PixelRect? frame = null, WindowPlacement? window = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        RequireFolder(folder);
        if (frame is not null && window is not null)
            throw new ArgumentException("Rahmen und Fensterlage schließen sich aus.", nameof(window));
        if (resumeSessionId is not null)
        {
            if (!IsSessionId(resumeSessionId))
                throw new ArgumentException("Die Sitzung der Übergabe ist keine Sitzungskennung.", nameof(resumeSessionId));
            if (continueSession)
                throw new ArgumentException("Fortsetzen und eine bestimmte Sitzung schließen sich aus.", nameof(resumeSessionId));
        }

        var args = new List<string>(24);
        AddValue(args, LaunchOptions.CwdOption, folder);
        AddFrame(args, frame);
        AddWindow(args, window);
        if (continueSession)
        {
            args.Add(ContinueArgument);
            args.Add(LaunchOptions.FromStartOption);   // der neue Prozess weiß, dass „Fortsetzen“ ohne bestimmte Sitzung kam
        }
        else if (resumeSessionId is not null)
        {
            // eine gewöhnliche Sitzung mit --resume; ohne Merker --cockpit-from-start (ContinueHint gilt nur für --continue).
            args.Add(ResumeArgument);
            args.Add(resumeSessionId);
        }
        AddTestOptions(args, current);
        return args.AsReadOnly();
    }

    /// <summary>Argumente einer neuen Zentrale: <c>--cockpit-start</c>, mit <paramref name="pickFolder"/> dazu
    /// <c>--cockpit-pick-folder</c>, dann die Prüf-Optionen von <paramref name="current"/>; nie Ordner, Merker oder
    /// Claude-Argumente des laufenden Cockpits.</summary>
    public static IReadOnlyList<string> BuildCentral(LaunchOptions current, bool pickFolder)
    {
        ArgumentNullException.ThrowIfNull(current);
        var args = new List<string>(20) { LaunchOptions.StartOption };
        if (pickFolder) args.Add(LaunchOptions.PickFolderOption);
        AddTestOptions(args, current);
        return args.AsReadOnly();
    }

    /// <summary>Argumente eines Cockpits, das sich an die laufende Hintergrund-Sitzung <paramref name="jobId"/> hängt: <c>--cockpit-cwd ‹folder›</c>, die Prüf-Optionen von <paramref name="current"/>, zuletzt <c>attach ‹jobId›</c>.
    /// <paramref name="folder"/> muss vollständig sein, <paramref name="jobId"/> eine Kurzkennung nach
    /// <see cref="HookOrigin.IsValidJobId"/>; sonst <see cref="ArgumentException"/>.</summary>
    public static IReadOnlyList<string> BuildAttach(LaunchOptions current, string folder, string jobId, PixelRect? frame = null, WindowPlacement? window = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        RequireFolder(folder);
        if (frame is not null && window is not null)
            throw new ArgumentException("Rahmen und Fensterlage schließen sich aus.", nameof(window));
        if (!HookOrigin.IsValidJobId(jobId))
            throw new ArgumentException("Keine gültige Kurzkennung einer Hintergrund-Sitzung.", nameof(jobId));

        var args = new List<string>(24);
        AddValue(args, LaunchOptions.CwdOption, folder);
        AddFrame(args, frame);
        AddWindow(args, window);
        AddTestOptions(args, current);
        args.Add(AttachArgument);
        args.Add(jobId);
        return args.AsReadOnly();
    }

    /// <summary>Kurzkennung der Hintergrund-Sitzung, wenn die Claude-Argumente eines Cockpits mit <c>attach ‹kurzkennung›</c>
    /// beginnen (die Form von <see cref="BuildAttach"/>; ordinal, Kurzkennung nach <see cref="HookOrigin.IsValidJobId"/>;
    /// weitere Argumente danach zählen nicht); sonst null.</summary>
    public static string? AttachTarget(IReadOnlyList<string>? claudeArgs) =>
        claudeArgs is { Count: >= 2 } && string.Equals(claudeArgs[0], AttachArgument, StringComparison.Ordinal)
                                      && HookOrigin.IsValidJobId(claudeArgs[1])
            ? claudeArgs[1]
            : null;

    /// <summary>Der Ordner muss ein vollständiger Pfad sein (sonst <see cref="ArgumentException"/>); so beginnt sein Wert nie mit
    /// „--“, und <see cref="LaunchOptions.Parse"/> im neuen Prozess nimmt ihn als Wert.</summary>
    private static void RequireFolder(string folder)
    {
        if (string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder))
            throw new ArgumentException("Der Ordner der Übergabe muss ein vollständiger Pfad sein.", nameof(folder));
    }

    /// <summary>Arbeitsverzeichnis des neuen Prozesses (Kopf, „ProcessDirectory“): der Zielordner eines Cockpits
    /// (<c>--cockpit-cwd ‹ordner›</c> vorn, vollständig), sonst <paramref name="programDirectory"/> – eine Zentrale nie in
    /// einem Projektordner. <paramref name="programDirectory"/> muss vollständig sein.</summary>
    public static string ProcessDirectory(IReadOnlyList<string> args, string programDirectory)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (string.IsNullOrEmpty(programDirectory) || !Path.IsPathFullyQualified(programDirectory))
            throw new ArgumentException("Der Programmordner muss ein vollständiger Pfad sein.", nameof(programDirectory));
        return args.Count >= 2
               && string.Equals(args[0], LaunchOptions.CwdOption, StringComparison.Ordinal)
               && !string.IsNullOrEmpty(args[1]) && Path.IsPathFullyQualified(args[1])
            ? args[1]
            : programDirectory;
    }

    /// <summary>Die Prüf-Optionen von <paramref name="current"/> als Paare in der festen Reihenfolge der Übergabe, je nur wenn
    /// gesetzt.</summary>
    public static IReadOnlyList<string> TestArguments(LaunchOptions current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var args = new List<string>(20);
        AddValue(args, LaunchOptions.ArchiveSourceOption, current.ArchiveSource);
        AddValue(args, LaunchOptions.RecentFoldersOption, current.RecentFoldersFile);
        AddValue(args, LaunchOptions.ArtifactViewDataOption, current.ArtifactViewData);
        AddValue(args, LaunchOptions.TasksDataOption, current.TasksData);
        AddValue(args, LaunchOptions.TaskClaudeOption, current.TaskClaude);
        AddValue(args, LaunchOptions.ArtifactCatalogOption, current.ArtifactCatalog);
        AddValue(args, LaunchOptions.CockpitsDirOption, current.CockpitsDir);
        AddValue(args, LaunchOptions.AgentsProbeOption, current.AgentsProbe);
        AddValue(args, LaunchOptions.StatsDataOption, current.StatsData);
        AddValue(args, LaunchOptions.ArchiveDefaultOption, current.ArchiveDefault);
        AddValue(args, LaunchOptions.ArchiveDefaultFreeOption,
                 current.ArchiveDefaultFreeGb?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AddValue(args, LaunchOptions.GuideDataOption, current.GuideData);
        AddValue(args, LaunchOptions.UpdateFeedOption, current.UpdateFeed);
        AddValue(args, LaunchOptions.UpdateDataOption, current.UpdateData);
        AddValue(args, LaunchOptions.UpdateKeyOption, current.UpdateKey);
        AddValue(args, LaunchOptions.LanguageOption, current.Language is { } language ? UiLanguageRules.Code(language) : null);
        return args.AsReadOnly();
    }

    /// <summary>Ob <paramref name="claudeArgs"/> mehr enthält als die Argumente, die ein Wiederöffnen selbst setzt:
    /// <c>--resume ‹GUID›</c>, <c>--continue</c> oder <c>attach ‹Kennung›</c> (jeweils allein). Leer: false.</summary>
    public static bool HasOwnClaudeArgs(IReadOnlyList<string> claudeArgs)
    {
        ArgumentNullException.ThrowIfNull(claudeArgs);
        return claudeArgs.Count switch
        {
            0 => false,
            1 => !string.Equals(claudeArgs[0], ContinueArgument, StringComparison.Ordinal),
            2 => !((string.Equals(claudeArgs[0], ResumeArgument, StringComparison.Ordinal) && IsSessionId(claudeArgs[1]))
                   || AttachTarget(claudeArgs) is not null),
            _ => true,
        };
    }

    /// <summary>Die Prüf-Optionen des laufenden Cockpits in fester Reihenfolge, je nur wenn gesetzt (Kopf).</summary>
    private static void AddTestOptions(List<string> args, LaunchOptions current) => args.AddRange(TestArguments(current));

    /// <summary>Zielordner aus <c>central-new</c> bzw. dem Ordnerdialog (Kopf): normalisiert oder null.</summary>
    public static string? TargetFolder(string? path, Func<string, bool> directoryExists)
    {
        ArgumentNullException.ThrowIfNull(directoryExists);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        return directoryExists(full) ? full : null;
    }

    /// <summary>Erster vorhandener Ordner unter gezogenen Pfaden (<c>central-drop-folder</c>); null, wenn keiner dabei ist.</summary>
    public static string? FirstDroppedFolder(IEnumerable<string> paths, Func<string, bool> directoryExists)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(directoryExists);
        foreach (var path in paths)
        {
            if (TargetFolder(path, directoryExists) is { } folder) return folder;
        }
        return null;
    }

    /// <summary>Ob <paramref name="value"/> die Form einer Sitzungskennung von Claude hat: genau eine GUID
    /// <c>xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx</c> aus Hex-Zeichen, ohne Klammern und ohne Leerraum. Die Kennung kommt aus
    /// Claudes Ausgabe (<c>session_id</c>) und geht als Argument an Claude; so beginnt sie nie mit „-“.</summary>
    public static bool IsSessionId(string? value) => value is not null && SessionIdPattern().IsMatch(value);

    // \z statt $: $ ließe ein abschließendes „\n“ zu.
    [GeneratedRegex(@"^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SessionIdPattern();

    /// <summary>Der Rahmen als ein Argument <c>--cockpit-frame=links,oben,breite,höhe</c>; ohne Rahmen nichts. Ein Rahmen, den
    /// <see cref="LaunchOptions.Parse"/> ablehnte (Breite oder Höhe nicht größer als 0, ein Wert außerhalb ±32 767), ist ein
    /// Programmfehler (<see cref="ArgumentOutOfRangeException"/>).</summary>
    private static void AddFrame(List<string> args, PixelRect? frame)
    {
        if (frame is not { } r) return;
        long width = (long)r.Right - r.Left, height = (long)r.Bottom - r.Top;
        foreach (var v in new[] { (long)r.Left, r.Top, width, height })
            if (v is < -32767 or > 32767) throw new ArgumentOutOfRangeException(nameof(frame));
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(frame));
        args.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{LaunchOptions.FrameOption}={r.Left},{r.Top},{width},{height}"));
    }

    /// <summary>Die Lage als ein Argument <c>--cockpit-window=links,oben,breite,höhe[,max]</c>; ohne Lage nichts. Eine Lage, die <see cref="LaunchOptions.Parse"/> ablehnte (Breite
    /// oder Höhe nicht größer als 0, ein Wert außerhalb ±32 767), ist ein Programmfehler (<see cref="ArgumentOutOfRangeException"/>).</summary>
    private static void AddWindow(List<string> args, WindowPlacement? window)
    {
        if (window is not { } w) return;
        foreach (var v in new[] { w.Left, w.Top, w.Width, w.Height })
            if (v is < -32767 or > 32767) throw new ArgumentOutOfRangeException(nameof(window));
        if (w.Width <= 0 || w.Height <= 0) throw new ArgumentOutOfRangeException(nameof(window));
        args.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{LaunchOptions.WindowOption}={w.Left},{w.Top},{w.Width},{w.Height}{(w.Maximized ? ",max" : "")}"));
    }

    /// <summary>Option mit Wert als zwei Argumente; ohne Wert nichts.</summary>
    private static void AddValue(List<string> args, string option, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        args.Add(option);
        args.Add(value);
    }
}
