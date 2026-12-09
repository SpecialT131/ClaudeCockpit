// workflow-meta-review-branch.js – Testdaten für WorkflowScriptMeta: die ersten Zeilen eines Review-Workflows in einer früheren Fassung (feste Testdaten, folgen dem Workflow nicht), Stand: 2026-12-09
export const meta = {
  name: 'review-branch',
  description: 'Review des aktuellen Branches vor dem Merge: Korrektheit, Projektregeln und Wahrheit der Doku, jeder Befund adversarial geprüft',
  whenToUse: 'Vor dem Merge eines Branches in main. Argumente: {"base": "main"} (Standard main). Braucht ein git-Repository.',
  phases: [
    { title: 'Umfang', detail: 'auflisten, was sich auf dem Branch geändert hat' },
    { title: 'Review', detail: 'ein Prüfer je Dimension' },
    { title: 'Gegenprüfung', detail: 'je Befund ein Skeptiker, der ihn zu widerlegen versucht' },
  ],
}
