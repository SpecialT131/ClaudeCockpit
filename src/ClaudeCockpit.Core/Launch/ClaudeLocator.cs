// ClaudeLocator.cs – findet die ausführbare Datei von Claude Code
// Zweck: Reihenfolge 1) Einstellung claudePath, 2) claude.exe im PATH, 3) Standardort des
//        nativen Installers (%USERPROFILE%\.local\bin\claude.exe), 4) claude.cmd im PATH (npm-Installation).
//        Der npm-Starter claude.cmd (aus PATH oder Einstellung) ruft nur
//        <Ordner>\node_modules\@anthropic-ai\claude-code\bin\claude.exe %* auf; existiert diese Datei, wird sie
//        direkt gestartet. Nur wenn sie fehlt, Rückfall über cmd.exe (Befehlszeile: WindowsCommandLine.BuildViaCmd;
//        cmd.exe kann %, ^ und & in Argumenten verändern). Andere .cmd- und .bat-Dateien laufen immer über cmd.exe.
// Stand: 2026-10-20
namespace ClaudeCockpit.Core.Launch;

/// <param name="Executable">das gestartete Programm: claude.exe bzw. beim Rückfall cmd.exe.</param>
/// <param name="CmdScript">beim Rückfall der Starter (.cmd/.bat), den cmd.exe ausführt; sonst null.</param>
/// <param name="Source">woher der Pfad stammt (für Protokoll und Statusleiste).</param>
public sealed record ClaudeLaunch(string Executable, string? CmdScript, string Source)
{
    /// <summary>true, wenn über cmd.exe gestartet wird (Rückfall für .cmd/.bat).</summary>
    public bool ViaCmd => CmdScript is not null;
}

public static class ClaudeLocator
{
    private const string NpmStarter = "claude.cmd";

    public static ClaudeLaunch? Find(
        string? configuredPath,
        string? pathVariable,
        string? userProfile,
        string? comSpec,
        Func<string, bool>? fileExists = null)
    {
        var exists = fileExists ?? File.Exists;

        if (!string.IsNullOrWhiteSpace(configuredPath) && exists(configuredPath))
            return Resolve(configuredPath, comSpec, exists, "Einstellung claudePath", "Einstellung claudePath (npm, claude.exe)");

        var dirs = (pathVariable ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"'))
            .ToList();

        foreach (var d in dirs)
        {
            var exe = Path.Combine(d, "claude.exe");
            if (exists(exe)) return new ClaudeLaunch(exe, null, "PATH");
        }

        if (!string.IsNullOrEmpty(userProfile))
        {
            var native = Path.Combine(userProfile, ".local", "bin", "claude.exe");
            if (exists(native)) return new ClaudeLaunch(native, null, "nativer Installer");
        }

        foreach (var d in dirs)
        {
            var cmd = Path.Combine(d, NpmStarter);
            if (exists(cmd)) return Resolve(cmd, comSpec, exists, "PATH (npm)", "PATH (npm, claude.exe)");
        }
        return null;
    }

    private static ClaudeLaunch Resolve(string path, string? comSpec, Func<string, bool> exists, string source, string packagedSource)
    {
        if (string.Equals(Path.GetFileName(path), NpmStarter, StringComparison.OrdinalIgnoreCase))
        {
            var packaged = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty,
                "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe");
            if (exists(packaged)) return new ClaudeLaunch(packaged, null, packagedSource);
        }
        return Wrap(path, comSpec, source);
    }

    private static ClaudeLaunch Wrap(string path, string? comSpec, string source)
    {
        if (path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            var cmd = string.IsNullOrEmpty(comSpec) ? "cmd.exe" : comSpec;
            return new ClaudeLaunch(cmd, path, source);
        }
        return new ClaudeLaunch(path, null, source);
    }
}
