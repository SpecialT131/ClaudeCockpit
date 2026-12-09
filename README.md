# Claude Cockpit

Claude Cockpit ist ein nativer Windows-Wrapper um das unveränderte Claude Code CLI: ein Terminal (ConPTY und
xterm.js in WebView2) und daneben eine Oberfläche für Agenten, Workflows und Übergaben. Claude Code selbst wird
nicht verändert; das Cockpit startet `claude.exe` und reicht die Argumente durch.

Geschrieben in C# mit .NET 10, WPF und WebView2.

## Voraussetzungen

- Windows 10 (Version 2004 oder neuer) oder Windows 11, x64
- ein installiertes Claude Code (`claude.exe`)
- die WebView2-Runtime von Microsoft (unter Windows 11 meist schon vorhanden; fehlt sie, weist das Setup darauf hin)

## Installation

Die Datei `ClaudeCockpit-Setup-X.Y.Z.exe` aus den Releases dieses Repositorys herunterladen und ausführen. Das
Setup installiert für den angemeldeten Nutzer und braucht keine Administratorrechte.

## Aus dem Quellcode bauen

Gebraucht wird das .NET SDK 10 (siehe `global.json`) und PowerShell 7.

```powershell
pwsh -File scripts\build.ps1          # bauen und testen
pwsh -File scripts\build.ps1 -Setup   # zusätzlich das Setup nach artifacts\setup bauen
```

Für `-Setup` werden zusätzlich die C++-Build-Tools gebraucht (Visual Studio Build Tools mit „Desktopentwicklung
mit C++“), weil einige Programme mit NativeAOT übersetzt werden. Inno Setup lädt das Skript selbst als
NuGet-Paket.

Bauen für den eigenen, nichtkommerziellen Gebrauch ist von der Lizenz gedeckt (siehe „Lizenz“); weitergeben darf
man das Ergebnis nicht.

## Lizenz

Der Quelltext ist einsehbar (source-available), das Projekt ist aber **nicht Open Source**. Es steht unter der
Lizenz PolyForm Strict 1.0.0; der vollständige Text steht in der Datei `LICENSE`.

- Erlaubt ist die nichtkommerzielle Nutzung, zum Beispiel zum Ausprobieren, Lernen und für den privaten Gebrauch.
- Weitergabe, Änderung, eigene Fassungen und jede geschäftliche Nutzung brauchen die schriftliche Erlaubnis des
  Urhebers.
- Das Bauen aus dem Quellcode für den eigenen nichtkommerziellen Gebrauch zählt zur erlaubten Nutzung.

## Kontakt

Anfragen, auch zu Erlaubnissen nach der Lizenz, bitte als Issue in diesem Repository stellen. Sicherheitslücken
bitte nicht als Issue melden, sondern wie in `SECURITY.md` beschrieben.

## Beiträge

Pull Requests werden nicht angenommen. Hinweise und Fehlerberichte sind als Issue willkommen.

## Fremde Bestandteile

Das Cockpit liefert Bestandteile anderer mit, die unter eigenen Lizenzen stehen. Lizenzen und Hinweise dazu stehen
in `installer/THIRD-PARTY-NOTICES.txt`. Die Datei `LICENSE` gilt nur für den eigenen Code des Cockpits.
