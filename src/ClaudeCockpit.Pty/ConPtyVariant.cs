// ConPtyVariant.cs – welche ConPTY aktiv ist (für Log und Statusleiste)
// Zweck: Variante mit Dateiversion von OpenConsole.exe
//        ins Log und in die Statusleiste (Tooltip, session.info.conpty).
// Stand: 2026-10-20

namespace ClaudeCockpit.Pty;

public sealed record ConPtyVariant(bool Bundled, string? HostVersion, string Description);
