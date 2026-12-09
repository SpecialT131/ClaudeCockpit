// KeyboardLayoutTests.cs – Regeln für den Layoutwechsel im Betrieb: wann die Strg-Tabelle keymap neu an die
//                          Seite geht (KeymapTracker) und wie aus einem HKL die Kennung des Layouts wird
//                          (KeyboardLayoutId), ohne Fenster getestet
// Stand: 2026-10-21
using ClaudeCockpit.Core.Terminal;

namespace ClaudeCockpit.Core.Tests;

public sealed class KeymapTrackerTests
{
    private const long De = 0x04070407;  // Sprache Deutsch, Tastatur Deutsch
    private const long Us = 0x04090407;  // Sprache Deutsch, Tastatur US
    private const uint UiThread = 100;      // Thread des Cockpit-Fensters (WPF)
    private const uint BrowserThread = 200; // Thread des Fokusfensters im WebView2 (Browserprozess)

    [Fact]
    public void Vor_dem_ersten_ready_wird_nichts_gesendet()
    {
        var tracker = new KeymapTracker();

        Assert.False(tracker.Observe(Us, windowOpen: true));
        Assert.False(tracker.HasSeenReady);
    }

    [Fact]
    public void Gleiches_Layout_wie_beim_ready_wird_nicht_erneut_gesendet()
    {
        var tracker = new KeymapTracker();
        tracker.ReadySent(De);

        Assert.True(tracker.HasSeenReady);
        Assert.False(tracker.Observe(De, windowOpen: true));
    }

    [Fact]
    public void Ein_Wechsel_wird_genau_einmal_gesendet()
    {
        // Zeitgeber und Sofortprüfung beim Aktivieren können denselben Wechsel melden: nur einmal senden.
        var tracker = new KeymapTracker();
        tracker.ReadySent(De);

        Assert.True(tracker.Observe(Us, windowOpen: true));
        Assert.False(tracker.Observe(Us, windowOpen: true));
        Assert.Equal(Us, tracker.SentLayout);
    }

    [Fact]
    public void Zurück_zum_alten_Layout_wird_wieder_gesendet()
    {
        var tracker = new KeymapTracker();
        tracker.ReadySent(De);

        Assert.True(tracker.Observe(Us, windowOpen: true));
        Assert.True(tracker.Observe(De, windowOpen: true));
        Assert.Equal(De, tracker.SentLayout);
    }

    [Fact]
    public void Während_das_Fenster_schließt_wird_nichts_gesendet_und_nichts_vermerkt()
    {
        var tracker = new KeymapTracker();
        tracker.ReadySent(De);

        Assert.False(tracker.Observe(Us, windowOpen: false));
        Assert.Equal(De, tracker.SentLayout);
    }

    [Fact]
    public void Unbekanntes_Layout_wird_ignoriert()
    {
        // 0 = Fokus-Thread nicht bestimmbar (Fokus außerhalb des Fensters, GetGUIThreadInfo gescheitert).
        var tracker = new KeymapTracker();
        tracker.ReadySent(De);

        Assert.False(tracker.Observe(0, windowOpen: true));
        Assert.Equal(De, tracker.SentLayout);
        Assert.False(tracker.Observe(De, windowOpen: true));
    }

    [Fact]
    public void Erneutes_ready_ersetzt_das_gesendete_Layout()
    {
        // Neu geladene Seite (Renderer-Absturz): Sie bekommt beim ready immer eine Tabelle, auch für dasselbe Layout.
        var tracker = new KeymapTracker();
        tracker.ReadySent(De);
        Assert.True(tracker.Observe(Us, windowOpen: true));

        tracker.ReadySent(De);

        Assert.Equal(De, tracker.SentLayout);
        Assert.True(tracker.Observe(Us, windowOpen: true));
    }

    [Theory]
    [InlineData(Us, De, Us)] // Fokus-Thread bekannt: dessen Layout (das benutzt Chromium)
    [InlineData(0L, De, De)] // unbekannt (Fenster nicht aktiv, Fokus im eigenen UI-Thread): Layout des UI-Threads
    public void Beim_ready_gilt_das_Layout_des_Fokus_Threads(long focusLayout, long threadLayout, long expected)
    {
        Assert.Equal(expected, KeymapTracker.LayoutForReady(focusLayout, threadLayout));
    }

    [Fact]
    public void Fokus_in_einem_anderen_Thread_zählt()
    {
        Assert.Equal(Us, KeymapTracker.ObservableLayout(BrowserThread, UiThread, Us));
    }

    [Fact]
    public void Fokus_im_eigenen_UI_Thread_zählt_nicht()
    {
        // Hauptfenster oder HwndHost des WebView2: Das Layout des UI-Threads bleibt nach einem Wechsel im Terminal alt; die keymap dient nur Tasten, die Chromium verarbeitet.
        Assert.Equal(0L, KeymapTracker.ObservableLayout(UiThread, UiThread, De));
    }

    [Fact]
    public void Ohne_Thread_des_Fokusfensters_gibt_es_kein_Layout()
    {
        Assert.Equal(0L, KeymapTracker.ObservableLayout(0, UiThread, De));
    }

    [Fact]
    public void Rückkehr_ins_Fenster_sendet_kein_veraltetes_Layout()
    {
        // Start in DE, im Terminal auf US, dann Alt+Tab weg und zurück. Beim Aktivieren liegt der Fokus
        // kurz im Hauptfenster (UI-Thread, Layout noch DE), danach wieder im Browser (US): keine neue keymap.
        var tracker = new KeymapTracker();
        tracker.ReadySent(De);
        Assert.True(tracker.Observe(KeymapTracker.ObservableLayout(BrowserThread, UiThread, Us), windowOpen: true));

        Assert.False(tracker.Observe(KeymapTracker.ObservableLayout(UiThread, UiThread, De), windowOpen: true));
        Assert.False(tracker.Observe(KeymapTracker.ObservableLayout(BrowserThread, UiThread, Us), windowOpen: true));
        Assert.Equal(Us, tracker.SentLayout);
    }

    [Fact]
    public void Abfrageabstand_liegt_zwischen_300_und_500_ms()
    {
        Assert.InRange(KeymapTracker.PollInterval, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(500));
    }
}

public sealed class KeyboardLayoutIdTests
{
    private static readonly Dictionary<int, string> Variants = new() { [0x001] = "00020409", [0x012] = "00010407" };

    private static string? Lookup(int layoutId) => Variants.GetValueOrDefault(layoutId);

    [Theory]
    [InlineData(0x04070407L, "00000407")] // Deutsch, Tastatur Deutsch (gemessen: GetKeyboardLayoutNameW = 00000407)
    [InlineData(0x04090407L, "00000409")] // Deutsch, Tastatur US
    [InlineData(0x04090409L, "00000409")] // Englisch (USA), Tastatur US
    [InlineData(0x08070807L, "00000807")] // Deutsch (Schweiz)
    public void Normales_Layout_ergibt_das_hohe_Wort_als_KLID(long hkl, string expected)
    {
        Assert.Equal(expected, KeyboardLayoutId.FromHkl(hkl, Lookup));
    }

    [Theory]
    [InlineData(0xF0010409L)]          // US-International unter Englisch (USA)
    [InlineData(-0x0FFEFBF7L)]         // dasselbe HKL vorzeichenerweitert, wie es ein 64-Bit-Prozess bekommt
    public void Variante_kommt_über_die_Layout_Id(long hkl)
    {
        // 0xFYYYXXXX: YYY = „Layout Id“ unter HKLM\SYSTEM\CurrentControlSet\Control\Keyboard Layouts\<KLID>.
        Assert.Equal(unchecked((long)0xFFFFFFFFF0010409), -0x0FFEFBF7L); // Probe der Testdaten
        Assert.Equal("00020409", KeyboardLayoutId.FromHkl(hkl, Lookup));
    }

    [Fact]
    public void Variante_der_eigenen_Sprache_kommt_über_die_Layout_Id()
    {
        // Sprache Deutsch, Tastatur Deutsch (IBM): KLID 00010407 hat dieselbe Sprache wie das HKL.
        Assert.Equal("00010407", KeyboardLayoutId.FromHkl(0xF0120407L, Lookup));
    }

    [Fact]
    public void Variante_unter_anderer_Sprache_kommt_ebenfalls_über_die_Layout_Id()
    {
        // Sprache Deutsch, Tastatur US-International (KLID 00020409, Layout Id 0001). Bewusste Abweichung von Mozilla:
        // Dort fällt eine Variante, deren KLID eine andere Sprache hat als das HKL, durch den Filter; hier zählt nur die
        // Layout Id über alle Sprachen.
        Assert.Equal("00020409", KeyboardLayoutId.FromHkl(0xF0010407L, Lookup));
    }

    [Fact]
    public void Unbekannte_Variante_fällt_auf_die_Sprache_zurück()
    {
        Assert.Equal("00000409", KeyboardLayoutId.FromHkl(0xF0990409L, Lookup));
    }

    [Theory]
    [InlineData("0002040")]   // zu kurz
    [InlineData("0002040X")]  // keine Hexziffer
    [InlineData("")]
    public void Ungültige_KLID_aus_der_Registry_fällt_auf_die_Sprache_zurück(string klid)
    {
        Assert.Equal("00000409", KeyboardLayoutId.FromHkl(0xF0010409L, _ => klid));
    }

    [Fact]
    public void Kleinbuchstaben_der_Registry_werden_groß()
    {
        Assert.Equal("A0000409", KeyboardLayoutId.FromHkl(0xF0010409L, _ => "a0000409"));
    }

    [Theory]
    [InlineData(0xE0010411L, "E0010411")]   // KLID = HKL
    [InlineData(-0x1FFEFBEFL, "E0010411")]  // vorzeichenerweitert (64 Bit)
    public void Altes_IME_ergibt_das_ganze_HKL(long hkl, string expected)
    {
        Assert.Equal(expected, KeyboardLayoutId.FromHkl(hkl, Lookup));
    }

    [Theory]
    [InlineData(0x00000407L, "00000407")] // hohes Wort 0: keine Gerätekennung → Sprache (Rückfall wie bisher)
    [InlineData(0xB0000407L, "00000407")] // 0xA000–0xDFFF: nicht belegt → Sprache
    public void Seltsames_HKL_fällt_auf_die_Sprache_zurück(long hkl, string expected)
    {
        Assert.Equal(expected, KeyboardLayoutId.FromHkl(hkl, Lookup));
    }

    [Fact]
    public void Abfrage_der_Varianten_nur_bei_Varianten()
    {
        var asked = new List<int>();
        KeyboardLayoutId.FromHkl(0x04070407L, id =>
        {
            asked.Add(id);
            return null;
        });

        Assert.Empty(asked);
    }

    [Fact]
    public void Ohne_Abfragefunktion_wirft()
    {
        Assert.Throws<ArgumentNullException>(() => KeyboardLayoutId.FromHkl(0x04070407L, null!));
    }

    [Fact]
    public void Name_kommt_aus_der_Bestimmung()
    {
        Exception? reported = null;

        var name = KeyboardLayoutId.NameOrLanguage(0xF0020409L, () => "00010409", ex => reported = ex);

        Assert.Equal("00010409", name);
        Assert.Null(reported);
    }

    [Theory]
    [InlineData(0x04090407L, "00000407")] // Sprache Deutsch, Tastatur US
    [InlineData(-0x0FFEFBF7L, "00000409")] // Variante 0xF0010409 vorzeichenerweitert (64 Bit)
    public void Scheitert_die_Bestimmung_gilt_die_Sprachkennung(long hkl, string expected)
    {
        // Der Name ist rein informativ, die Tabelle muss trotzdem hinausgehen.
        var failure = new InvalidOperationException("Registry");
        Exception? reported = null;

        var name = KeyboardLayoutId.NameOrLanguage(hkl, () => throw failure, ex => reported = ex);

        Assert.Equal(expected, name);
        Assert.Same(failure, reported);
    }

    [Fact]
    public void Ohne_Meldefunktion_fällt_die_Bestimmung_still_auf_die_Sprache_zurück()
    {
        Assert.Equal("00000407", KeyboardLayoutId.NameOrLanguage(0x04090407L, () => throw new IOException()));
    }

    [Fact]
    public void Wirft_die_Meldefunktion_bleibt_es_bei_der_Sprachkennung()
    {
        var name = KeyboardLayoutId.NameOrLanguage(
            0x04090407L, () => throw new IOException(), _ => throw new InvalidOperationException("Protokoll"));

        Assert.Equal("00000407", name);
    }

    [Fact]
    public void Tabelle_der_Varianten_aus_der_Registry()
    {
        var map = KeyboardLayoutId.VariantMap(
        [
            ("00000407", null),      // normales Layout: keine Layout Id
            ("00020409", "0001"),
            ("00010407", "0012"),
            ("00010409", "0002"),
            ("0001040X", "0003"),    // kein gültiger KLID
            ("00030409", "zz"),      // keine Hexzahl
            ("00040409", "1001"),    // mehr als drei Hexziffern Wert (> 0xFFF) passt in kein HKL
            ("00050409", " 0004 "), // Leerraum wird ignoriert
            ("00060409", "0001"),    // doppelt: der erste gewinnt
        ]);

        Assert.Equal(
            new Dictionary<int, string> { [0x001] = "00020409", [0x012] = "00010407", [0x002] = "00010409", [0x004] = "00050409" },
            map);
    }
}
