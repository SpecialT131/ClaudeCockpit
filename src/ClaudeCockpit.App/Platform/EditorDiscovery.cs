// EditorDiscovery.cs – erkennt die Editoren auf dem Rechner einmal je Prozess im Hintergrund (Registry, Umgebung, Platte)
// Stand: 2026-12-06
using System.Diagnostics;
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Editors;
using Microsoft.Win32;

namespace ClaudeCockpit.App.Platform;

internal sealed class EditorDiscovery(FileLog log)
{
    private const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";

    private readonly Lock _gate = new();
    private Task<IReadOnlyList<DetectedEditor>>? _task;

    /// <summary>Erkennung anstoßen (einmal je Prozess; weitere Aufrufe tun nichts).</summary>
    public void Start() => _ = GetAsync();

    /// <summary>Die erkannten Editoren (Reihenfolge des Katalogs); startet die Erkennung, falls noch nicht geschehen. Die
    /// Aufgabe endet nie mit einer Ausnahme.</summary>
    public Task<IReadOnlyList<DetectedEditor>> GetAsync()
    {
        lock (_gate)
            return _task ??= Task.Run(Detect);
    }

    private IReadOnlyList<DetectedEditor> Detect()
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var found = EditorDetection.Detect(Sources(),
                (source, ex) => log.Warn($"Editor-Erkennung: Quelle „{source}“ nicht lesbar ({ex.GetType().Name}, HRESULT 0x{ex.HResult:X8})."));
            var ids = found.Count == 0 ? "keine" : string.Join(", ", found.Select(f => f.PresetId));   // de: Protokoll
            log.Info($"Editoren erkannt: {ids} ({watch.ElapsedMilliseconds} ms).");
            return found;
        }
        catch (Exception ex)
        {
            log.Error($"Editor-Erkennung fehlgeschlagen ({ex.GetType().Name}); keine Editoren erkannt.");
            return [];
        }
    }

    private static EditorSources Sources() => new(
        [
            new NamedSource("HKCU", exe => ReadDefault(RegistryHive.CurrentUser, RegistryView.Default, AppPathsKey + exe)),
            new NamedSource("HKLM 64", exe => ReadDefault(RegistryHive.LocalMachine, RegistryView.Registry64, AppPathsKey + exe)),
            new NamedSource("HKLM 32", exe => ReadDefault(RegistryHive.LocalMachine, RegistryView.Registry32, AppPathsKey + exe)),
        ],
        scheme => ReadDefault(RegistryHive.ClassesRoot, RegistryView.Default, scheme + @"\shell\open\command"),
        Environment.GetEnvironmentVariable,
        dir => Directory.Exists(dir) ? Directory.GetDirectories(dir) : [],
        File.Exists);

    /// <summary>Standardwert eines Schlüssels als Text (aufgelöst); fehlt der Schlüssel oder ist der Wert kein Text: null.</summary>
    private static string? ReadDefault(RegistryHive hive, RegistryView view, string subKey)
    {
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var key = root.OpenSubKey(subKey);
        return key?.GetValue(null) as string;
    }
}
