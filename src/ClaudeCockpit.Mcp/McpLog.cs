// McpLog.cs – Protokoll von cockpit-mcp.exe: ‹Protokollordner›\cockpit-mcp-JJJJ-MM-TT.log
// Stand: 2026-11-22
using System.Globalization;
using System.Text;
using ClaudeCockpit.Core.Logging;

namespace ClaudeCockpit.Mcp;

internal sealed class McpLog
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Lock _lock = new();
    private readonly string _folder;
    private readonly int _processId = Environment.ProcessId;

    /// <summary>Legt <paramref name="folder"/> an (Fehler werden übergangen; dann scheitert jeder Eintrag still).</summary>
    public McpLog(string folder)
    {
        _folder = folder;
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception)
        {
            // Bewusst alles: ohne Ordner läuft der Server trotzdem (Kopf, „Regeln“).
        }
    }

    public void Info(string text) => Write("INFO", text);

    public void Error(string text) => Write("FEHLER", text);

    private void Write(string level, string text)
    {
        var now = DateTime.Now;
        var oneLine = text.Replace('\r', ' ').Replace('\n', ' ');
        var line = string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd HH:mm:ss.fff} [{_processId}] {level} {oneLine}\r\n");
        var bytes = Utf8.GetBytes(line);
        var path = Path.Combine(_folder, LogFiles.McpFileName(DateOnly.FromDateTime(now)));
        lock (_lock)
        {
            if (OperatingSystem.IsWindows()) LogFileAppender.TryAppend(path, bytes); // wirft nie (Kopf, „Regeln“)
        }
    }
}
