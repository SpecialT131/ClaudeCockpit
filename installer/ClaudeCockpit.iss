; ClaudeCockpit.iss – Setup des Cockpits mit Inno Setup 7.1.0 (NuGet Tools.InnoSetup 7.1.0)
; Aufruf: nur über scripts\build.ps1 -Setup [-Pruefung] (installer\ClaudeCockpit.Installer.proj), mit den Defines
;         AppVersion (x.y.z), PublishDir (Ordner aus dotnet publish) und Pruefung (0 oder 1).
; Stand: 2026-12-17

#ifndef AppVersion
  #error "AppVersion fehlt (/DAppVersion=x.y.z)."
#endif
#ifndef PublishDir
  #error "PublishDir fehlt (/DPublishDir=<Ordner aus dotnet publish>)."
#endif
#ifndef Pruefung
  #define Pruefung "0"
#endif

#if Pruefung == "1"
  #define AppGuid "{F101D062-2525-4BBF-9537-7FFC9ACFA497}"
  #define AppName "Claude Cockpit Prüfung"
  #define Verb "ClaudeCockpitPruefung"
  #define SetupBaseName "ClaudeCockpit-Pruefung-Setup-" + AppVersion
#elif Pruefung == "0"
  #define AppGuid "{1F0F5F4F-6DB1-4D24-83D0-84379138F1C0}"
  #define AppName "Claude Cockpit"
  #define Verb "ClaudeCockpit"
  #define SetupBaseName "ClaudeCockpit-Setup-" + AppVersion
#else
  #error "Pruefung muss 0 oder 1 sein."
#endif

[Setup]
; Die AppId nie ändern: eine neue wäre eine zweite Installation. „{{“ ist für Inno ein einzelnes „{“.
AppId={{#AppGuid}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=SpecialT131
AppCopyright=Copyright 2026 SpecialT131
; Lizenzseite (PolyForm Strict 1.0.0): erscheint nur im sichtbaren Setup; /VERYSILENT überspringt sie, ein stilles Update läuft durch.
; LICENSE.rtf gibt den Wortlaut von ..\LICENSE formatiert wieder (Überschriften, Hervorhebungen statt Markdown-Zeichen);
; LicenseTests vergleicht beide Absatz für Absatz. Im Programmordner liegt weiter die Textdatei LICENSE ([Files]).
LicenseFile=LICENSE.rtf
; Name in „Einstellungen → Apps“ ohne Versionsnummer; die Version steht dort eigens.
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
AppMutex=ClaudeCockpit.Running
CloseApplications=no
ChangesEnvironment=yes
SetupIconFile=..\src\ClaudeCockpit.App\Assets\cockpit.ico
UninstallDisplayIcon={app}\ClaudeCockpit.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Relativ zu SourceDir (= Ordner dieses Skripts): artifacts\setup im Projektordner.
OutputDir=..\artifacts\setup
OutputBaseFilename={#SetupBaseName}

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "Symbol auf dem Desktop"; Flags: unchecked
Name: "addtopath"; Description: "Befehl „cockpit“ in neuen Eingabeaufforderungen"
Name: "contextmenu"; Description: "„{#AppName} hier öffnen“ im Explorer"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
; Ohne AppUserModelID: Taskleiste, Anheften und Sprungliste bleiben bei der Kennung, die Windows aus der exe ableitet.
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\ClaudeCockpit.exe"; Parameters: "--cockpit-start"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\ClaudeCockpit.exe"; Parameters: "--cockpit-start"; Tasks: desktopicon

[Registry]
#if Pruefung == "0"
; Toasts: DisplayName wie ToastRegistration, IconUri nur vom Setup.
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\ClaudeCockpit"; ValueType: string; ValueName: "DisplayName"; ValueData: "Claude Cockpit"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\ClaudeCockpit"; ValueType: expandsz; ValueName: "IconUri"; ValueData: "{app}\cockpit-256.png"; Flags: uninsdeletekey
#endif
; Explorer: Eltern zuerst, damit die Deinstallation (rückwärts) erst die Verben und dann leere Eltern löscht.
Root: HKCU; Subkey: "Software\Classes\Directory"; Tasks: contextmenu; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Directory\shell"; Tasks: contextmenu; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Directory\shell\{#Verb}"; ValueType: string; ValueName: ""; ValueData: "{#AppName} hier öffnen"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\{#Verb}"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\ClaudeCockpit.exe"""; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\{#Verb}\command"; ValueType: string; ValueName: ""; ValueData: """{app}\ClaudeCockpit.exe"" --cockpit-cwd ""%V\."""; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background"; Tasks: contextmenu; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell"; Tasks: contextmenu; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\{#Verb}"; ValueType: string; ValueName: ""; ValueData: "{#AppName} hier öffnen"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\{#Verb}"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\ClaudeCockpit.exe"""; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\{#Verb}\command"; ValueType: string; ValueName: ""; ValueData: """{app}\ClaudeCockpit.exe"" --cockpit-cwd ""%V\."""; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Drive"; Tasks: contextmenu; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Drive\shell"; Tasks: contextmenu; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Drive\shell\{#Verb}"; ValueType: string; ValueName: ""; ValueData: "{#AppName} hier öffnen"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Drive\shell\{#Verb}"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\ClaudeCockpit.exe"""; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Drive\shell\{#Verb}\command"; ValueType: string; ValueName: ""; ValueData: """{app}\ClaudeCockpit.exe"" --cockpit-cwd ""%V\."""; Tasks: contextmenu; Flags: uninsdeletekey
; PATH: nur {app}\bin mit cockpit.exe; entfernt wird er in [Code] (RemovePath).
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}\bin"; Tasks: addtopath; Check: NeedsAddPath(ExpandConstant('{app}\bin'))

; Die Prüfvariante startet nach dem Setup nichts (sie öffnete sonst mit Oberfläche ein Cockpit mit der echten Konfiguration).
#if Pruefung == "0"
[Run]
Filename: "{app}\ClaudeCockpit.exe"; Parameters: "--cockpit-start"; Description: "{#AppName} starten"; Flags: postinstall nowait skipifsilent
#endif

; Der Ordner der heruntergeladenen Setups und des Wiederöffnen-Zustands gehört der Installation
; (nur die echte Fassung; die Prüfvariante hat eigene Daten und fasst den echten Ordner nie an).
#if Pruefung == "0"
[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\ClaudeCockpit\updates"
#endif

#if Pruefung == "0"
[UninstallRun]
; Räumt auch Notifications\Settings\ClaudeCockpit und die Mitteilungszentrale auf.
Filename: "{app}\ClaudeCockpit.exe"; Parameters: "--cockpit-unregister-notifications"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterNotifications"
#endif

[Code]
const
  EnvironmentKey = 'Environment';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppGuid}_is1';
  WebView2ClientKey = 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  VerbName = '{#Verb}';
  OwnVersion = '{#AppVersion}';
  // Werkzeug-Server: Name wie McpStopSignal.FileName in Core; 20 × 250 ms = 5 s.
  McpServerExe = 'cockpit-mcp.exe';
  McpStopName = 'cockpit-mcp.stop';
  McpWaitSteps = 20;
  McpWaitStepMs = 250;

var
  HadDesktopIcon: Boolean;
  // Pfad der Signaldatei, solange sie liegen könnte; '' = keine.
  McpStopFile: String;

// True, wenn Dir noch nicht als eigener Teil in HKCU\Environment\Path steht (Groß-/Kleinschreibung egal).
function NeedsAddPath(Dir: String): Boolean;
var
  Path: String;
begin
  if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Path) then
  begin
    Result := True;
    Exit;
  end;
  Result := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Path) + ';') = 0;
end;

// Entfernt jeden Teil, der genau Dir ist, aus HKCU\Environment\Path; alle übrigen Teile (auch leere) bleiben in
// Reihenfolge und Schreibweise, der Typ bleibt REG_EXPAND_SZ (Vorbild VS Code, build/win32/code.iss). Ohne Fund kein
// Schreiben.
procedure RemovePath(Dir: String);
var
  Path, Rest, Part, NewPath: String;
  I, Start: Integer;
  Found, First: Boolean;
begin
  if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Path) then
    Exit;
  Rest := Path + ';';
  NewPath := '';
  First := True;
  Found := False;
  Start := 1;
  for I := 1 to Length(Rest) do
  begin
    if Rest[I] = ';' then
    begin
      Part := Copy(Rest, Start, I - Start);
      Start := I + 1;
      if CompareText(Part, Dir) = 0 then
        Found := True
      else
      begin
        if not First then
          NewPath := NewPath + ';';
        NewPath := NewPath + Part;
        First := False;
      end;
    end;
  end;
  if not Found then
    Exit;
  // Blieb nichts übrig, wird der Wert gelöscht statt leer zu stehen.
  if NewPath = '' then
  begin
    if RegDeleteValue(HKCU, EnvironmentKey, 'Path') then
      Log('PATH: Eintrag entfernt, Wert war danach leer und wurde gelöscht: ' + Dir)
    else
      Log('PATH: Eintrag nicht entfernt (Löschen des leeren Werts scheiterte): ' + Dir);
  end
  else if RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', NewPath) then
    Log('PATH: Eintrag entfernt: ' + Dir)
  else
    Log('PATH: Eintrag nicht entfernt (Schreiben scheiterte): ' + Dir);
end;

// Löscht das Verb unter ShellKey; True, wenn es da war.
function RemoveVerb(const ShellKey: String): Boolean;
begin
  Result := RegKeyExists(HKCU, ShellKey + '\' + VerbName);
  if Result then
  begin
    if RegDeleteKeyIncludingSubkeys(HKCU, ShellKey + '\' + VerbName) then
      Log('Explorer: Eintrag entfernt: ' + ShellKey + '\' + VerbName)
    else
      Log('Explorer: Eintrag nicht entfernt: ' + ShellKey + '\' + VerbName);
  end;
end;

// Nimmt das Explorer-Menü zurück (Häkchen beim Update abgewählt); leere Eltern nur, wenn ein Verb da war.
procedure RemoveContextMenu();
var
  Removed: Boolean;
begin
  Removed := RemoveVerb('Software\Classes\Directory\shell');
  if RemoveVerb('Software\Classes\Directory\Background\shell') then
    Removed := True;
  if RemoveVerb('Software\Classes\Drive\shell') then
    Removed := True;
  if Removed then
  begin
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Directory\shell');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Directory\Background\shell');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Directory\Background');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Directory');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Drive\shell');
    RegDeleteKeyIfEmpty(HKCU, 'Software\Classes\Drive');
  end;
end;

// Ziel der Verknüpfung LinkFile (WScript.Shell); leer, wenn nicht lesbar.
function ShortcutTarget(const LinkFile: String): String;
var
  Shell, Link: Variant;
begin
  Result := '';
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(LinkFile);
    Result := Link.TargetPath;
  except
    Log('Desktop: Ziel der Verknüpfung nicht lesbar: ' + LinkFile);
  end;
end;

// True, wenn die vorige Installation das Häkchen desktopicon hatte.
function PreviousHadDesktopIcon(): Boolean;
var
  Tasks: String;
begin
  Result := RegQueryStringValue(HKCU, UninstallKey, 'Inno Setup: Selected Tasks', Tasks)
    and (Pos(',desktopicon,', ',' + Lowercase(Tasks) + ',') > 0);
end;

// Löscht das Desktop-Symbol dieser Installation, wenn das Häkchen beim Update abgewählt ist. Nur, wenn die vorige
// Installation es gesetzt hatte und die Verknüpfung auf {app}\ClaudeCockpit.exe zeigt: eine selbst angelegte oder fremde
// gleichnamige Verknüpfung bleibt.
procedure RemoveDesktopIcon();
var
  LinkFile: String;
begin
  LinkFile := ExpandConstant('{autodesktop}\{#AppName}.lnk');
  if not FileExists(LinkFile) then
    Exit;
  if not HadDesktopIcon then
  begin
    Log('Desktop: Verknüpfung bleibt (die vorige Installation hatte das Symbol nicht): ' + LinkFile);
    Exit;
  end;
  if CompareText(ShortcutTarget(LinkFile), ExpandConstant('{app}\ClaudeCockpit.exe')) <> 0 then
  begin
    Log('Desktop: Verknüpfung bleibt (Ziel ist nicht dieses Cockpit): ' + LinkFile);
    Exit;
  end;
  if DeleteFile(LinkFile) then
    Log('Desktop: Symbol entfernt: ' + LinkFile)
  else
    Log('Desktop: Symbol nicht entfernt: ' + LinkFile);
end;

// Wert pv eines Clients von EdgeUpdate: da, nicht leer, nicht 0.0.0.0 (Anleitung von Microsoft zur WebView2-Runtime).
function HasWebView2Version(const RootKey: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(RootKey, WebView2ClientKey, 'pv', Version)
    and (Trim(Version) <> '') and (Trim(Version) <> '0.0.0.0');
end;

function WebView2Installed(): Boolean;
begin
  Result := HasWebView2Version(HKLM32) or HasWebView2Version(HKLM64) or HasWebView2Version(HKCU);
end;

// Millisekunden seit dem Systemstart (nur für die Zeile im Protokoll; Pascal Script kennt die Funktion nicht selbst).
function GetTickCount: DWord;
  external 'GetTickCount@kernel32.dll stdcall';

// Beendet laufende Werkzeug-Server aus {app}. True, wenn {app}\cockpit-mcp.exe danach
// gelöscht ist oder fehlt.
function StopMcpServers(): Boolean;
var
  Dir, Exe: String;
  I: Integer;
  Started: DWord;
begin
  Result := True;
  Dir := AddBackslash(ExpandConstant('{app}'));
  Exe := Dir + McpServerExe;
  if not FileExists(Exe) then
    Exit;
  if DeleteFile(Exe) then
  begin
    Log('Werkzeug-Server: keiner lief, cockpit-mcp.exe gelöscht.');
    Exit;
  end;
  McpStopFile := Dir + McpStopName;
  if SaveStringToFile(McpStopFile, 'stop', False) then
    Log('Werkzeug-Server: Signaldatei geschrieben, warte bis 5 s: ' + McpStopFile)
  else
    Log('Werkzeug-Server: Signaldatei nicht geschrieben: ' + McpStopFile);
  Started := GetTickCount;
  Result := False;
  for I := 1 to McpWaitSteps do
  begin
    Sleep(McpWaitStepMs);
    if DeleteFile(Exe) or not FileExists(Exe) then
    begin
      Result := True;
      Break;
    end;
  end;
  // Gleich nach dem Warten löschen: sonst hielte sie {app} bei der Deinstallation fest.
  if DeleteFile(McpStopFile) or not FileExists(McpStopFile) then
    McpStopFile := ''
  else
    Log('Werkzeug-Server: Signaldatei nicht gelöscht (nächster Versuch am Ende): ' + McpStopFile);
  if Result then
    Log('Werkzeug-Server: beendet, cockpit-mcp.exe nach ' + IntToStr(GetTickCount - Started) + ' ms gelöscht.')
  else
    Log('Werkzeug-Server: cockpit-mcp.exe nach 5 s noch in Gebrauch.');
end;

// Rückfall: eine Signaldatei, die StopMcpServers nicht löschen konnte; nur über den gemerkten Pfad.
procedure DeleteLeftoverStopFile();
begin
  if McpStopFile = '' then
    Exit;
  if DeleteFile(McpStopFile) then
    Log('Werkzeug-Server: Signaldatei am Ende gelöscht: ' + McpStopFile)
  else
    Log('Werkzeug-Server: Signaldatei auch am Ende nicht gelöscht: ' + McpStopFile);
  McpStopFile := '';
end;

// Vor dem Kopieren der Dateien: läuft ein Werkzeug-Server noch nach 5 s, bricht das Setup ab (still Exit-Code 7).
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
#if Pruefung == "1"
  // Prüfhaken der Rauchtests: ein Setup, das nach dem Start scheitert.
  if GetEnv('CLAUDE_COCKPIT_PRUEF_SETUP_FEHLER') = '1' then
  begin
    Result := 'Prüf-Fehlschlag (CLAUDE_COCKPIT_PRUEF_SETUP_FEHLER)';
    Exit;
  end;
#endif
  if not StopMcpServers() then
    Result := 'Ein Werkzeug-Server einer Hintergrund-Sitzung läuft noch (cockpit-mcp.exe) und ließ sich in 5 Sekunden '
      + 'nicht beenden. Bitte die Hintergrund-Sitzungen von Claude beenden oder kurz warten und das Setup dann erneut '
      + 'starten.';
end;

procedure DeinitializeSetup();
begin
  DeleteLeftoverStopFile();
end;

procedure DeinitializeUninstall();
begin
  DeleteLeftoverStopFile();
end;

function InitializeSetup(): Boolean;
var
  Installed: String;
  InstalledPacked, OwnPacked: Int64;
  Text: String;
begin
  Result := True;

  // Vor dem Überschreiben durch diese Installation merken, ob das Desktop-Symbol gewählt war.
  HadDesktopIcon := PreviousHadDesktopIcon();

  // Downgrade nur nach ausdrücklichem „Ja“; still = Nein.
  if RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Installed)
    and StrToVersion(Installed, InstalledPacked) and StrToVersion(OwnVersion, OwnPacked)
    and (ComparePackedVersion(InstalledPacked, OwnPacked) > 0) then
  begin
    Text := 'Installiert ist Version ' + Installed + ', dieses Setup enthält die ältere Version ' + OwnVersion
      + '. Trotzdem installieren?';
    Log('Älteres Setup: installiert ' + Installed + ', Setup ' + OwnVersion + '.');
    if WizardSilent() then
    begin
      Log('Still gestartet: Abbruch ohne Rückfrage.');
      Result := False;
      Exit;
    end;
    if SuppressibleMsgBox(Text, mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then
    begin
      Log('Abbruch: älteres Setup nicht bestätigt.');
      Result := False;
      Exit;
    end;
    Log('Älteres Setup bestätigt.');
  end;

  // Fehlt die WebView2-Runtime: Hinweis, Installation geht weiter.
  if not WebView2Installed() then
  begin
    Log('WebView2-Runtime nicht gefunden.');
    if not WizardSilent() then
      SuppressibleMsgBox('Für Claude Cockpit wird die WebView2-Runtime von Microsoft gebraucht: '
        + 'https://developer.microsoft.com/microsoft-edge/webview2/', mbInformation, MB_OK, IDOK);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if not WizardIsTaskSelected('addtopath') then
      RemovePath(ExpandConstant('{app}\bin'));
    if not WizardIsTaskSelected('contextmenu') then
      RemoveContextMenu();
    // Wie bei PATH und Menü: Inno nimmt das Symbol eines abgewählten Häkchens beim Update nicht zurück.
    if not WizardIsTaskSelected('desktopicon') then
      RemoveDesktopIcon();
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    // Nach der Rückfrage, vor dem Entfernen der Dateien; scheitert es, meldet Inno die Datei wie jede andere.
    if not StopMcpServers() then
      Log('Werkzeug-Server: läuft noch – die Deinstallation geht weiter.');
    RemovePath(ExpandConstant('{app}\bin'));
  end;
end;
