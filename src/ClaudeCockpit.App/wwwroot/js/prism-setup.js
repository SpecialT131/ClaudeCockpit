// prism-setup.js – Einstellungen für Prism, klassisches Skript, lädt vor den Prism-Dateien
// Zweck: Prism färbt nie von selbst (manual) und hört nicht auf Nachrichten eines Workers; die Seite ruft nur
//        Prism.tokenize über code-colors.js auf. Eine eigene Datei, weil die CSP `script-src 'self'` Inline-Skripte verbietet.
// Stand: 2026-11-07
globalThis.Prism = { manual: true, disableWorkerMessageHandler: true };
