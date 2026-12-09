// AssemblyInfo.cs – Einstellungen für alle Pty-Tests
// Zweck: Die Tests starten echte Pseudokonsolen und Prozesse und messen Zeiten (z. B. „Exited binnen 5 s“).
//        Parallel laufende Testklassen würden sich gegenseitig verlangsamen; deshalb läuft alles
//        nacheinander.
// Stand: 2026-10-20

[assembly: CollectionBehavior(DisableTestParallelization = true)]
