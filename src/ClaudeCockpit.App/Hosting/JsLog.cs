// JsLog.cs – Nachricht log der Oberfläche ins Protokoll des Cockpits (Hauptfenster und Agentenfenster)
// Stand: 2026-10-30
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.App.Hosting;

internal static class JsLog
{
    /// <summary>Höchstens so viele Zeichen Text je Zeile.</summary>
    public const int MaxText = 2000;

    /// <summary>Schreibt die Nachricht mit <paramref name="prefix"/> (etwa „js: “) in das Protokoll.</summary>
    public static void Write(FileLog log, string prefix, LogMessage js)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(js);
        var text = prefix + TextUtil.Clip(js.Text, MaxText);
        switch (js.Level)
        {
            case "error":
                log.Error(text);
                break;
            case "warn" or "warning":
                log.Warn(text);
                break;
            default:
                log.Info(text);
                break;
        }
    }
}
