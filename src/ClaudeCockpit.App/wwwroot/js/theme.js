// theme.js – Farbschema der Oberfläche und des Terminals
// Zweck: resolveTheme löst die Einstellung „theme“ zu dark oder light auf;
//        xtermThemeFromTokens und searchDecorationsFromTokens bauen die Farben für xterm.js und die Suche aus den
//        CSS-Variablen in css/tokens.css, activeMatchColorsFromTokens die des hervorgehobenen aktiven Treffers
//        (search-highlight.js). So stehen alle Farben in einer Datei, auch die des Terminals. resolveTermScheme löst die Einstellung „terminal.colorScheme“ zu werkbank oder windows auf;
//        das Ergebnis steht als data-term-scheme am Wurzelelement (page-entry.js), tokens.css wählt danach die --term-*.
//        Reines Modul: Den Wert einer Variablen liest die Funktion read (in der Seite getComputedStyle).
// Stand: 2026-11-25

/** CSS-Variablen je Schlüssel von ITheme (xterm.js 6). */
export const TERMINAL_TOKENS = {
  background: '--term-background',
  foreground: '--term-foreground',
  cursor: '--term-cursor',
  cursorAccent: '--term-cursor-accent',
  selectionBackground: '--term-selection-background',
  selectionInactiveBackground: '--term-selection-inactive-background',
  scrollbarSliderBackground: '--term-scrollbar',
  scrollbarSliderHoverBackground: '--term-scrollbar-hover',
  scrollbarSliderActiveBackground: '--term-scrollbar-active',
  black: '--term-black',
  red: '--term-red',
  green: '--term-green',
  yellow: '--term-yellow',
  blue: '--term-blue',
  magenta: '--term-magenta',
  cyan: '--term-cyan',
  white: '--term-white',
  brightBlack: '--term-bright-black',
  brightRed: '--term-bright-red',
  brightGreen: '--term-bright-green',
  brightYellow: '--term-bright-yellow',
  brightBlue: '--term-bright-blue',
  brightMagenta: '--term-bright-magenta',
  brightCyan: '--term-bright-cyan',
  brightWhite: '--term-bright-white',
};

/** CSS-Variablen je Feld von ISearchDecorationOptions (addon-search 0.16). */
export const SEARCH_TOKENS = {
  matchBackground: '--search-match-background',
  matchBorder: '--search-match-border',
  matchOverviewRuler: '--search-match-ruler',
  activeMatchBackground: '--search-active-background',
  activeMatchBorder: '--search-active-border',
  activeMatchColorOverviewRuler: '--search-active-ruler',
};

/**
 * CSS-Variablen der eigenen Hervorhebung des aktiven Suchtreffers (search-highlight.js): Hintergrund und Schrift,
 * beide #RRGGBB (Decoration-API). Der Hintergrund ist derselbe wie activeMatchBackground des Addons.
 */
export const ACTIVE_MATCH_TOKENS = {
  background: '--search-active-background',
  foreground: '--search-active-foreground',
};

/**
 * @param {string | undefined} setting Wert von config.terminal.theme
 * @param {boolean | undefined} prefersDark Ergebnis von matchMedia('(prefers-color-scheme: dark)').matches
 * @returns {'dark' | 'light'}
 */
export function resolveTheme(setting, prefersDark) {
  if (setting === 'dark') return 'dark';
  if (setting === 'light') return 'light';
  return prefersDark === false ? 'light' : 'dark';
}

/**
 * @param {unknown} value Wert von config.terminal.colorScheme
 * @returns {'werkbank' | 'windows'}
 */
export function resolveTermScheme(value) {
  return value === 'windows' ? 'windows' : 'werkbank';
}

/** @param {(name: string) => string} read liefert den Wert einer CSS-Variablen */
export function xtermThemeFromTokens(read) {
  return fromTokens(TERMINAL_TOKENS, read);
}

/** @param {(name: string) => string} read liefert den Wert einer CSS-Variablen */
export function searchDecorationsFromTokens(read) {
  return fromTokens(SEARCH_TOKENS, read);
}

/** @param {(name: string) => string} read liefert den Wert einer CSS-Variablen; → { background, foreground } */
export function activeMatchColorsFromTokens(read) {
  return fromTokens(ACTIVE_MATCH_TOKENS, read);
}

function fromTokens(tokens, read) {
  const result = {};
  for (const key of Object.keys(tokens)) {
    const raw = read(tokens[key]);
    const value = typeof raw === 'string' ? raw.trim() : '';
    if (value.length > 0) result[key] = value;
  }
  return result;
}
