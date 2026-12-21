// Stand: 2026-12-21
using System.Globalization;
using System.Text;
using ClaudeCockpit.Core.Logging;

namespace ClaudeCockpit.Core.Handover;

public sealed class HandoverLog
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _folder;
    private readonly int _processId = Environment.ProcessId;
    private bool _folderReady;

    /// <summary>Merkt nur den Ordner; angelegt wird er bei der ersten Zeile.</summary>
    public HandoverLog(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _folder = folder;
    }

    public void Info(string text) => Write("INFO", text);

    public void Error(string text) => Write("FEHLER", text);   // de: Protokoll

    private void Write(string level, string text)
    {
        try
        {
            if (!Path.IsPathFullyQualified(_folder)) return;
            var now = DateTime.Now;
            var oneLine = (text ?? "").Replace('\r', ' ').Replace('\n', ' ');
            var line = string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd HH:mm:ss.fff} [{_processId}] {level} {oneLine}\r\n");
            if (!_folderReady)
            {
                Directory.CreateDirectory(_folder);
                _folderReady = true;
            }
            var path = Path.Combine(_folder, LogFiles.HandoverFileName(DateOnly.FromDateTime(now)));
            if (OperatingSystem.IsWindows()) LogFileAppender.TryAppend(path, Utf8.GetBytes(line));   // wirft nie
        }
        catch (Exception)
        {
            // Bewusst alles (Kopf, „Regeln“): ohne Protokoll arbeitet das Programm weiter.
        }
    }
}
