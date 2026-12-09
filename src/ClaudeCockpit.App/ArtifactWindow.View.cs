// ArtifactWindow.View.cs – die Zeile der Anzeige claude.ai im Fenster der abgedockten Anzeige
// Stand: 2026-12-06
using ClaudeCockpit.App.Platform;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App;

public partial class ArtifactWindow
{
    /// <summary>Hängt das Steuerelement der Anzeige in die zweite Zeile (Hauptfenster, Laden am Ort „Fenster“).</summary>
    /// <exception cref="InvalidOperationException">wenn das Fenster schon zu ist.</exception>
    internal void AddView(WebView2 control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (IsClosed)
            throw new InvalidOperationException("Das Fenster der Anzeige ist schon zu.");
        ViewContainer.Children.Add(control);
    }

    /// <summary>Fokus in ein Steuerelement der Anzeige dieses Fensters – nur bei aktivem Fenster und nur, wenn es in der zweiten Zeile liegt; nie in Activated. Wirft nie.</summary>
    internal void FocusView(WebView2 control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (IsClosed || !IsActive || !ViewContainer.Children.Contains(control)) return;
        try
        {
            control.Focus();
        }
        catch (Exception ex)
        {
            LogFailure("Fokus in die Anzeige", ex); // de: Protokoll
        }
    }

    /// <summary>Der Fokus liegt in der Anzeige: Aktivieren nimmt ihn ihr nicht (Rahmen, FocusAfterActivation).</summary>
    private protected override bool FocusStaysOutsideWebView()
    {
        try
        {
            return WebViewFocus.IsWithin(_context.ViewHandle());
        }
        catch (Exception ex)
        {
            LogFailure("Fokusabfrage der Anzeige", ex); // de: Protokoll
            return false;
        }
    }
}
