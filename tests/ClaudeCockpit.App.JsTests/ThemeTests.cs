// ThemeTests.cs – Tests für theme.js (resolveTheme, xtermThemeFromTokens, searchDecorationsFromTokens, TERMINAL_TOKENS)
// Zweck: übernimmt die Prüfungen der Task-9-Vorlage (task-9-jstests.mjs, Abschnitt theme.js) wörtlich in das Gate. Seit Plan
//        resolveTermScheme.
// Stand: 2026-11-25
namespace ClaudeCockpit.App.JsTests;

public sealed class ThemeTests
{
    private static void Check(string body) => JsModule.Load("theme.js").Check(body);

    [Fact]
    public void ResolveTermScheme_Standard_werkbank() => Check("""
        // TA2: „werkbank“ (Standard) und „windows“; ein unbekannter oder fehlender Wert gilt als Standard (wörtlich, wie der Host).
        eq([
          resolveTermScheme(undefined), resolveTermScheme('windows'), resolveTermScheme('xyz'), resolveTermScheme('werkbank'),
          resolveTermScheme(null), resolveTermScheme('Windows'), resolveTermScheme(''), resolveTermScheme(42),
        ], ['werkbank', 'windows', 'werkbank', 'werkbank', 'werkbank', 'werkbank', 'werkbank', 'werkbank'], 'resolveTermScheme');
        """);

    [Fact]
    public void ResolveTheme() => Check("""
        eq([
          resolveTheme('dark', false), resolveTheme('light', true),
          resolveTheme('system', true), resolveTheme('system', false),
          resolveTheme(undefined, true), resolveTheme('Dark', false), resolveTheme('system', undefined),
        ], ['dark', 'light', 'dark', 'light', 'dark', 'light', 'dark'], 'resolveTheme');
        """);

    [Fact]
    public void XtermThemeFromTokens_liest_getrimmte_Werte_leere_entfallen() => Check("""
        const values = { '--term-background': ' #0c0c0c ', '--term-foreground': '#cccccc', '--term-red': '' };
        const theme = xtermThemeFromTokens(name => values[name] ?? '');
        eq(theme, { background: '#0c0c0c', foreground: '#cccccc' }, 'Thema');
        """);

    [Fact]
    public void TERMINAL_TOKENS_deckt_die_16_Farben_und_Grundfarben_ab() => Check("""
        const keys = Object.keys(TERMINAL_TOKENS);
        const need = ['background', 'foreground', 'cursor', 'cursorAccent', 'selectionBackground',
          'black', 'red', 'green', 'yellow', 'blue', 'magenta', 'cyan', 'white',
          'brightBlack', 'brightRed', 'brightGreen', 'brightYellow', 'brightBlue', 'brightMagenta', 'brightCyan', 'brightWhite'];
        eq(need.filter(k => keys.indexOf(k) < 0), [], 'fehlende Schlüssel');
        """);

    [Fact]
    public void SearchDecorationsFromTokens() => Check("""
        const d = searchDecorationsFromTokens(name => ({
          '--search-match-background': '#333333', '--search-match-border': '#555555', '--search-match-ruler': '#777777',
          '--search-active-background': '#444444', '--search-active-border': '#666666', '--search-active-ruler': '#888888',
        })[name] ?? '');
        eq(d, {
          matchBackground: '#333333', matchBorder: '#555555', matchOverviewRuler: '#777777',
          activeMatchBackground: '#444444', activeMatchBorder: '#666666', activeMatchColorOverviewRuler: '#888888',
        }, 'Dekorationen');
        """);

    [Fact]
    public void Farben_des_aktiven_Treffers_aus_den_Tokens() => Check("""
        // Review Task 9, K1: eigene Dekoration über der Auswahl mit Hinter- und Vordergrund (Kontrast steht fest).
        const c = activeMatchColorsFromTokens(name => ({
          '--search-active-background': ' #e8c26a ', '--search-active-foreground': '#0c0c0c',
        })[name] ?? '');
        eq(c, { background: '#e8c26a', foreground: '#0c0c0c' }, 'Farben');
        eq(activeMatchColorsFromTokens(() => ''), {}, 'ohne Tokens nichts');
        """);
}
