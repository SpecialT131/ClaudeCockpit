// FileLog.cs – Protokoll des Cockpits: %LOCALAPPDATA%\ClaudeCockpit\logs\cockpit-JJJJ-MM-TT.log
// Stand: 2026-11-22
using System.Globalization;
using System.IO;
using System.Text;
using ClaudeCockpit.Core.Logging;

namespace ClaudeCockpit.App.Logging;

internal sealed class FileLog
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Lock _lock = new();
    private readonly string _folder;
    private readonly int _processId = Environment.ProcessId;

    private FileLog(string folder) => _folder = folder;

    /// <summary>Standardordner <c>%LOCALAPPDATA%\ClaudeCockpit\logs</c>.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "logs");

    /// <summary>Pfad der Datei, in die der nächste Eintrag geht (für Meldungen an den Nutzer).</summary>
    public string CurrentPath => Path.Combine(_folder, LogFiles.FileName(DateOnly.FromDateTime(DateTime.Now)));

    /// <summary>Legt den Ordner an und löscht abgelaufene Protokolle; Fehler dabei werden übergangen.</summary>
    public static FileLog Open(string folder)
    {
        var log = new FileLog(folder);
        try
        {
            Directory.CreateDirectory(folder);
            var today = DateOnly.FromDateTime(DateTime.Now);
            foreach (var path in Directory.EnumerateFiles(folder, LogFiles.SearchPattern))
            {
                if (!LogFiles.IsExpired(Path.GetFileName(path), today)) continue;
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* nächstes Mal */ }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Ohne Ordner scheitert jeder Eintrag still; das Cockpit läuft trotzdem.
        }
        return log;
    }

    public void Info(string text) => Write("INFO", text);

    public void Warn(string text) => Write("WARNUNG", text);

    public void Error(string text, Exception? exception = null) =>
        Write("FEHLER", exception is null ? text : text + Environment.NewLine + exception);

    private void Write(string level, string text)
    {
        var now = DateTime.Now;
        var line = string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd HH:mm:ss.fff} [{_processId}] {level} {text}{Environment.NewLine}");
        var bytes = Utf8.GetBytes(line);
        var path = Path.Combine(_folder, LogFiles.FileName(DateOnly.FromDateTime(now)));
        lock (_lock)
        {
            LogFileAppender.TryAppend(path, bytes); // wirft nie (Kopf, „Regeln“)
        }
    }
}
