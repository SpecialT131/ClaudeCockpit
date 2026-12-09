// DroppedPaths.cs – Pfade gezogener Dateien und Ordner aus den AdditionalObjects einer Nachricht der Seite
// Stand: 2026-11-20
using System.IO;
using Microsoft.Web.WebView2.Core;

namespace ClaudeCockpit.App.Hosting;

internal static class DroppedPaths
{
    /// <summary>Pfade aus den AdditionalObjects (CoreWebView2File.Path, ersatzweise FileInfo.FullName), in ihrer Reihenfolge.</summary>
    public static List<string> From(CoreWebView2WebMessageReceivedEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var paths = new List<string>();
        foreach (var item in args.AdditionalObjects)
        {
            var path = item switch
            {
                CoreWebView2File file => file.Path,
                FileInfo info => info.FullName,
                _ => null,
            };
            if (!string.IsNullOrEmpty(path))
                paths.Add(path);
        }
        return paths;
    }
}
