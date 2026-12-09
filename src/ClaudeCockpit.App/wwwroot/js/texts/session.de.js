// session.de.js – deutsche Texte des Zustands „nicht bereit“ der Hauptsitzung
// Zweck: Der Host meldet einen Code (NotReadyCodes), die Seite bildet den Satz (ohne Punkt);
//        Gegenstück texts/session.en.js (gleiche Schlüssel). Die Codes stehen in Core/Agents/NotReadyCodes.cs.
// Stand: 2026-12-05

export default Object.freeze({
  notReady: Object.freeze({
    starting: 'Claude startet noch',
    ended: 'Sitzung beendet',
    question: 'Frage offen',
    permission: 'Freigabe offen',
    working: 'Claude arbeitet',
  }),
  // Unbekannter oder fehlender Code (z. B. von einer neueren Version).
  notReadyUnknown: 'Claude ist nicht bereit',
});
