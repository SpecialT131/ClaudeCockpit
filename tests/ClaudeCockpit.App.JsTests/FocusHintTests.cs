// FocusHintTests.cs – Tests für focus-hint.js (focusHintAction, Wortlaute der Hinweise zur Fokus-Ansicht)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class FocusHintTests
{
    private static void Check(string body) => JsModule.Load("focus-hint.js").Check(body);

    [Fact]
    public void Angebot_bei_ausgeschalteter_Fokus_Ansicht_einmal() => Check("""
        const base = { focusView: false, focusViewHint: true, shownThisProcess: false, altSeen: false, sinceFirstOutputMs: 0 };
        eq(focusHintAction(base), 'offer', 'Angebot');
        eq(focusHintAction({ ...base, shownThisProcess: true }), 'none', 'schon gezeigt');
        eq(focusHintAction({ ...base, focusViewHint: false }), 'none', 'nicht mehr fragen');
        eq(focusHintAction({ ...base, altSeen: true }), 'offer', 'Puffer ohne Belang für das Angebot');
        """);

    [Fact]
    public void Vollbild_Hinweis_nur_sicher() => Check("""
        const on = { focusView: true, focusViewHint: true, shownThisProcess: false, altSeen: false, sinceFirstOutputMs: 10000 };
        eq(focusHintAction(on), 'needs-fullscreen', 'nach 10 s ohne Vollbild');
        eq(focusHintAction({ ...on, sinceFirstOutputMs: 20000 }), 'needs-fullscreen', 'später');
        eq(focusHintAction({ ...on, sinceFirstOutputMs: 9999 }), 'none', 'vor 10 s');
        eq(focusHintAction({ ...on, sinceFirstOutputMs: null }), 'none', 'ohne erste Ausgabe');
        eq(focusHintAction({ ...on, sinceFirstOutputMs: undefined }), 'none', 'ohne Zeit');
        eq(focusHintAction({ ...on, altSeen: true }), 'none', 'Vollbild gesehen');
        eq(focusHintAction({ ...on, focusViewHint: false }), 'needs-fullscreen', 'unabhängig vom Angebot');
        """);

    [Fact]
    public void Unsicher_schweigt() => Check("""
        eq(focusHintAction(undefined), 'none', 'kein Zustand');
        eq(focusHintAction({}), 'none', 'leer');
        eq(focusHintAction({ focusViewHint: true }), 'none', 'Fokus-Ansicht unbekannt');
        """);

    [Fact]
    public void Wortlaute() => Check("""
        eq(FOCUS_HINT_TEXT, 'Fokus-Ansicht wie in Cowork: Bearbeitungen eingeklappt, nur Antworten.', 'Angebot');
        eq(FOCUS_HINT_ENABLE, 'Einschalten', 'Knopf');
        eq(FOCUS_HINT_NEVER, 'Nicht mehr fragen', 'Knopf');
        eq(FOCUS_HINT_ENABLED_TEXT, 'Gilt ab dem nächsten Start von Claude.', 'nach Einschalten');
        eq(FOCUS_NEEDS_FULLSCREEN_TEXT,
          'Die Fokus-Ansicht wirkt nur in Claudes Vollbildmodus. Einmal /tui fullscreen in Claude eingeben.', 'Vollbild');
        eq(FULLSCREEN_WAIT_MS, 10000, 'Frist');
        """);

    // Wortlaute der Hinweise zur Fokus-Ansicht englisch (Glossar: focus view); die Entscheidung bleibt gleich.
    [Fact]
    public void Fokus_Hinweis_englisch() => JsModule.LoadWithQuery("?lang=en", "focus-hint.js").Check("""
        eq(FOCUS_HINT_TEXT, 'Focus view as in Cowork: edits collapsed, answers only.', 'Angebot');
        eq(FOCUS_HINT_ENABLE, 'Turn on', 'Knopf');
        eq(FOCUS_HINT_NEVER, "Don't ask again", 'Knopf');
        eq(FOCUS_HINT_ENABLED_TEXT, 'Applies from the next start of Claude.', 'nach Einschalten');
        eq(FOCUS_NEEDS_FULLSCREEN_TEXT, "The focus view only works in Claude's fullscreen mode. Enter /tui fullscreen in Claude once.", 'Vollbild');
        eq(focusHintAction({ focusView: false, focusViewHint: true, shownThisProcess: false }), 'offer', 'Entscheidung unverändert');
        eq(FULLSCREEN_WAIT_MS, 10000, 'Frist');
        """);
}
