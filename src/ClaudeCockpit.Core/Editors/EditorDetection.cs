// EditorDetection.cs – welche Editoren auf dem Rechner sind: App Paths, URL-Protokoll, bekannte Ordner
// Zweck: Die Regeln der Erkennung als reine Funktion; die Quellen (Registry, Umgebung, Dateisystem) gibt die App als
//        Rückrufe herein (Platform/EditorDiscovery.cs), so ist alles ohne Registry und Platte testbar.
// Stand: 2026-10-26
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Editors;

/// <summary>Eine benannte Quelle für App Paths: liest den Standardwert von <c>App Paths\&lt;ExeName&gt;</c> (null = keiner).</summary>
public sealed record NamedSource(string Name, Func<string, string?> Read);

/// <summary>Die Quellen der Erkennung (in der App: Registry, Umgebung, Dateisystem; nie auf dem UI-Thread).</summary>
/// <param name="AppPaths">Leser für <c>App Paths</c> in der Reihenfolge HKCU, HKLM 64 Bit, HKLM 32 Bit.</param>
/// <param name="ProtocolCommand">Schema → Standardwert von <c>HKCR\&lt;schema&gt;\shell\open\command</c> (null = keiner).</param>
/// <param name="EnvironmentVariable">Name → Wert der Umgebungsvariable (null = nicht gesetzt).</param>
/// <param name="Subdirectories">Ordner → volle Pfade seiner Unterordner (leer, wenn es ihn nicht gibt).</param>
/// <param name="FileExists">ob es die Datei gibt (nur für Pfade, die die Pfadregel bestanden haben).</param>
public sealed record EditorSources(
    IReadOnlyList<NamedSource> AppPaths,
    Func<string, string?> ProtocolCommand,
    Func<string, string?> EnvironmentVariable,
    Func<string, IReadOnlyList<string>> Subdirectories,
    Func<string, bool> FileExists);

public static class EditorDetection
{
    /// <summary>Die erkannten Editoren in der Reihenfolge von <see cref="EditorCatalog.Presets"/>, ohne Notepad (Kopf).
    /// <paramref name="sourceFailed"/> bekommt Name der Quelle und Ausnahme, wenn eine Quelle wirft (nie den Pfad).</summary>
    public static IReadOnlyList<DetectedEditor> Detect(EditorSources sources, Action<string, Exception>? sourceFailed = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var found = new List<DetectedEditor>();
        foreach (var preset in EditorCatalog.Presets)
        {
            if (preset.Id == "notepad") continue;   // Rückfall, kein Eintrag im Dialog
            if (Find(preset, sources, sourceFailed) is { } exe)
                found.Add(new DetectedEditor(preset.Id, preset.DisplayName, exe));
        }
        return found.AsReadOnly();
    }

    /// <summary>Wert aus <c>App Paths</c>: getrimmt, ein Paar umschließender Anführungszeichen entfernt und wieder getrimmt; leer → null. Prüft nichts weiter (das macht die Annahme in <see cref="Detect"/>).</summary>
    public static string? FromAppPathsValue(string? value)
    {
        var s = value?.Trim();
        if (s is { Length: >= 2 } && s[0] == '"' && s[^1] == '"')
            s = s[1..^1].Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    /// <summary>
    /// Kandidaten eines bekannten Pfads (Kopf, „Regeln“ (3)): <c>%NAME%</c> ersetzt (fehlt oder leer → keine Kandidaten), je
    /// Abschnitt <c>*</c> jeder Unterordner, absteigend ordinal nach Namen; ein Ordner wird nur aufgelistet, wenn er die
    /// Pfadregel besteht. Die Kandidaten selbst sind noch nicht geprüft.
    /// </summary>
    public static IReadOnlyList<string> ExpandKnownPath(string pattern, Func<string, string?> environmentVariable,
        Func<string, IReadOnlyList<string>> subdirectories)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(environmentVariable);
        ArgumentNullException.ThrowIfNull(subdirectories);
        if (ExpandVariables(pattern, environmentVariable) is not { } expanded) return [];
        var result = new List<string>();
        Expand(expanded, subdirectories, result);
        return result.AsReadOnly();
    }

    private static string? Find(EditorPreset preset, EditorSources sources, Action<string, Exception>? sourceFailed)
    {
        foreach (var exeName in preset.ExeNames)
        {
            foreach (var reader in sources.AppPaths)
            {
                if (Probe($"App Paths {reader.Name} ({exeName})", () => [FromAppPathsValue(reader.Read(exeName))]) is { } hit)
                    return hit;
            }
        }
        foreach (var scheme in preset.ProtocolSchemes)
        {
            if (Probe($"URL-Protokoll ({scheme})",
                    () => [sources.ProtocolCommand(scheme) is { } command ? EditorCatalog.ExeFromProtocolCommand(command) : null]) is { } hit)
                return hit;
        }
        foreach (var pattern in preset.KnownPaths)
        {
            if (Probe($"bekannter Ordner ({preset.Id})",
                    () => ExpandKnownPath(pattern, sources.EnvironmentVariable, sources.Subdirectories)) is { } hit)
                return hit;
        }
        return null;

        // Erster angenommener Kandidat der Quelle; wirft sie (auch beim Prüfen der Datei), nur melden und weiter.
        string? Probe(string source, Func<IReadOnlyList<string?>> candidates)
        {
            try
            {
                foreach (var candidate in candidates())
                {
                    if (Accept(preset, candidate, sources.FileExists) is { } exe)
                        return exe;
                }
            }
            catch (Exception ex)
            {
                sourceFailed?.Invoke(source, ex);
            }
            return null;
        }
    }

    /// <summary>Pfadregel zuerst, dann <c>.exe</c>, Name aus <c>ExeNames</c>, erst dann die Platte.</summary>
    private static string? Accept(EditorPreset preset, string? candidate, Func<string, bool> fileExists)
    {
        if (candidate is null || UrlPolicy.CheckLocalPath(candidate) is not { } exe) return null;
        if (!string.Equals(Path.GetExtension(exe), ".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (!preset.ExeNames.Contains(Path.GetFileName(exe), StringComparer.OrdinalIgnoreCase)) return null;
        return fileExists(exe) ? exe : null;
    }

    /// <summary><c>%NAME%</c> ersetzen; ein fehlender oder leerer Wert → null. Ein einzelnes <c>%</c> bleibt wörtlich.</summary>
    private static string? ExpandVariables(string pattern, Func<string, string?> environmentVariable)
    {
        var sb = new System.Text.StringBuilder();
        var i = 0;
        while (i < pattern.Length)
        {
            var start = pattern.IndexOf('%', i);
            var end = start < 0 ? -1 : pattern.IndexOf('%', start + 1);
            if (end < 0)
            {
                sb.Append(pattern, i, pattern.Length - i);
                break;
            }
            sb.Append(pattern, i, start - i);
            var value = environmentVariable(pattern[(start + 1)..end]);
            if (string.IsNullOrEmpty(value)) return null;
            sb.Append(value);
            i = end + 1;
        }
        return sb.ToString();
    }

    /// <summary>Den ersten Abschnitt <c>*</c> durch jeden Unterordner ersetzen (absteigend ordinal nach Namen, bei gleichem
    /// Namensanfang meist die neueste Version zuerst), rekursiv.</summary>
    private static void Expand(string path, Func<string, IReadOnlyList<string>> subdirectories, List<string> result)
    {
        var star = path.IndexOf(@"\*\", StringComparison.Ordinal);
        if (star < 0)
        {
            result.Add(path);
            return;
        }
        var folder = path[..star];
        var rest = path[(star + 3)..];
        if (UrlPolicy.CheckLocalPath(folder) is not { } checkedFolder) return;   // kein Auflisten eines gesperrten Ordners
        foreach (var dir in subdirectories(checkedFolder).OrderByDescending(d => Path.GetFileName(d.TrimEnd('\\')), StringComparer.Ordinal))
            Expand(Path.Join(dir, rest), subdirectories, result);
    }
}
