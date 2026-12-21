# build.ps1 – baut die Lösung, führt die Tests aus und baut auf Wunsch das Setup
# Aufruf: pwsh -File scripts\build.ps1 [-Configuration Debug|Release] [-NoTest]
#         pwsh -File scripts\build.ps1 -Setup [-Pruefung] [-SetupVersion x.y.z] [-NoTest]
# Stand: 2026-12-21
#Requires -Version 7
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [switch]$NoTest,
    [switch]$Setup,
    [switch]$Pruefung,
    [string]$SetupVersion
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'ClaudeCockpit.slnx'

$IsccSha256 = 'D06EBD38F38E3CEE60A3C50CC45BD449D77E0BC6A5CABC607EA9886808E4DE1A'
$IsccDllSha256 = [ordered]@{
    'ISCmplr.dll' = 'A7A58961CA61BFB2570E66A29B40021B887C9A41D3CBF3AE79611538257864EE'
    'ISPP.dll'    = 'F875DDF920F17DCEAAAD05280DAFD6D5376A1A4111CBD5FE97BFC47C286B5A41'
}

function Stop-Build([string]$Text) {
    Write-Host $Text -ForegroundColor Red
    exit 1
}

function Initialize-NativeTools {
    $hint = 'Für den Starter fehlen die C++-Build-Tools (MSVC-Linker und vswhere.exe). Installieren: Visual Studio Build Tools mit „Desktopentwicklung mit C++“, dann erneut aufrufen.'
    $installerDir = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    $vswhere = Join-Path $installerDir 'vswhere.exe'
    if (-not (Test-Path $vswhere -PathType Leaf)) { Stop-Build "$hint`nNicht gefunden: $vswhere" }
    $vs = @(& $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath) |
        Where-Object { $_ } | Select-Object -First 1
    if (-not $vs) { Stop-Build "$hint`nKeine Installation mit Microsoft.VisualStudio.Component.VC.Tools.x86.x64 gefunden." }
    if (-not (Test-Path (Join-Path $vs 'VC\Auxiliary\Build\vcvarsall.bat') -PathType Leaf)) { Stop-Build "$hint`nvcvarsall.bat fehlt unter $vs." }
    $link = Get-ChildItem (Join-Path $vs 'VC\Tools\MSVC\*\bin\Hostx64\x64\link.exe') -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $link) { Stop-Build "$hint`nlink.exe fehlt unter $vs\VC\Tools\MSVC." }
    if (-not (($env:PATH -split ';') -contains $installerDir)) { $env:PATH = "$installerDir;$env:PATH" }
    Write-Host "C++-Build-Tools: $($link.FullName)"
}

function Find-EmbeddedPath([string]$Folder, [string[]]$Needles) {
    $ignoreCase = [StringComparison]::OrdinalIgnoreCase
    $forms = [System.Collections.Generic.List[string]]::new()
    foreach ($needle in $Needles) {
        if ([string]::IsNullOrEmpty($needle)) { continue }
        $trimmed = $needle.TrimEnd('\', '/')
        if ($trimmed.Length -eq 0 -or $trimmed -match '^[A-Za-z]:$') { continue }
        foreach ($form in $trimmed.Replace('/', '\'), $trimmed.Replace('\', '/')) {
            if (-not @($forms | Where-Object { [string]::Equals($_, $form, $ignoreCase) })) { $forms.Add($form) }
        }
    }
    $atBoundary = {
        param([string]$Text, [string]$Probe)
        $index = $Text.IndexOf($Probe, $ignoreCase)
        while ($index -ge 0) {
            $next = $index + $Probe.Length
            if ($next -ge $Text.Length) { return $index }
            $c = $Text[$next]
            if (-not ([char]::IsLetterOrDigit($c) -or $c -eq '_' -or $c -eq '-' -or $c -eq '.')) { return $index }
            $index = $Text.IndexOf($Probe, $index + 1, $ignoreCase)
        }
        -1
    }
    $base = (Resolve-Path -LiteralPath $Folder).ProviderPath.TrimEnd('\')
    $hits = [System.Collections.Generic.List[string]]::new()
    foreach ($item in Get-ChildItem -LiteralPath $base -Recurse -File -Force) {
        $relative = $item.FullName.Substring($base.Length + 1)
        $bytes = [IO.File]::ReadAllBytes($item.FullName)
        $views = @(
            @{ Encoding = 'ASCII'; Text = [Text.Encoding]::Latin1.GetString($bytes) }
            foreach ($start in 0, 1) {
                $count = [Math]::Max(0, ($bytes.Length - $start) -band -2)
                $chars = [char[]]::new($count / 2)
                if ($count -gt 0) { [Buffer]::BlockCopy($bytes, $start, $chars, 0, $count) }
                @{ Encoding = 'UTF-16LE'; Text = [string]::new($chars) }
            })
        $seen = [System.Collections.Generic.HashSet[string]]::new()
        foreach ($view in $views) {
            foreach ($form in $forms) {
                $probe = if ($view.Encoding -eq 'ASCII') { [Text.Encoding]::Latin1.GetString([Text.Encoding]::UTF8.GetBytes($form)) } else { $form }
                if ((& $atBoundary $view.Text $probe) -ge 0 -and $seen.Add($view.Encoding + '|' + $form)) {
                    $hits.Add(('{0}: {1} ({2})' -f $relative, $form, $view.Encoding))
                }
            }
        }
    }
    $hits.ToArray()
}
function Test-PublishFolder([string]$Folder) {
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($file in 'ClaudeCockpit.exe', 'conpty.dll', 'x64\OpenConsole.exe', 'wwwroot\index.html', 'cockpit-256.png', 'bin\cockpit.exe', 'cockpit-statusline.exe', 'cockpit-handover.exe', 'cockpit-mcp.exe', 'cockpit-update.exe') {
        if (-not (Test-Path (Join-Path $Folder $file) -PathType Leaf)) { $problems.Add("fehlt: $file") }
    }
    foreach ($file in 'cockpit-statusline.dll', 'cockpit-statusline.runtimeconfig.json', 'cockpit-statusline.deps.json') {
        if (Test-Path (Join-Path $Folder $file)) { $problems.Add("nicht ausliefern (Weiterleiter ist NativeAOT): $file") }
    }
    foreach ($file in 'cockpit-mcp.dll', 'cockpit-mcp.runtimeconfig.json', 'cockpit-mcp.deps.json') {
        if (Test-Path (Join-Path $Folder $file)) { $problems.Add("nicht ausliefern (MCP-Server ist NativeAOT): $file") }
    }
    foreach ($file in 'cockpit-update.dll', 'cockpit-update.runtimeconfig.json', 'cockpit-update.deps.json') {
        if (Test-Path (Join-Path $Folder $file)) { $problems.Add("nicht ausliefern (Hilfsprogramm ist NativeAOT): $file") }
    }
    foreach ($file in 'cockpit-handover.dll', 'cockpit-handover.runtimeconfig.json', 'cockpit-handover.deps.json') {
        if (Test-Path (Join-Path $Folder $file)) { $problems.Add("nicht ausliefern (Übergabe-Programm ist NativeAOT): $file") }
    }
    if (-not (Test-Path (Join-Path $Folder 'de') -PathType Container)) { $problems.Add('fehlt: Ordner de') }
    $binExtra = @(Get-ChildItem (Join-Path $Folder 'bin') -Force -ErrorAction SilentlyContinue | Where-Object Name -ne 'cockpit.exe')
    foreach ($item in $binExtra) { $problems.Add("in bin nur cockpit.exe erwartet: $($item.Name)") }
    $unwanted = @(Get-ChildItem $Folder -Recurse -File -Include '*.pdb', '*.xml')
    foreach ($item in $unwanted) { $problems.Add("nicht ausliefern: $($item.FullName.Substring($Folder.Length + 1))") }
    foreach ($hit in @(Find-EmbeddedPath $Folder @($root, $env:USERPROFILE))) { $problems.Add("enthält Pfad: $hit") }
    if ($problems.Count -gt 0) { throw "Veröffentlichter Ordner unvollständig:`n  $($problems -join "`n  ")" }
    $files = @(Get-ChildItem $Folder -Recurse -File)
    $mib = ($files | Measure-Object Length -Sum).Sum / 1MB
    $dirs = (Get-ChildItem $Folder -Directory | ForEach-Object Name) -join ', '
    Write-Host ('Ordner geprüft: {0} Dateien, {1:N1} MiB, Unterordner {2}; cockpit.exe {3:N0} Bytes, cockpit-statusline.exe {4:N0} Bytes, cockpit-handover.exe {5:N0} Bytes, cockpit-mcp.exe {6:N0} Bytes, cockpit-update.exe {7:N0} Bytes' -f $files.Count, $mib, $dirs, (Get-Item (Join-Path $Folder 'bin\cockpit.exe')).Length, (Get-Item (Join-Path $Folder 'cockpit-statusline.exe')).Length, (Get-Item (Join-Path $Folder 'cockpit-handover.exe')).Length, (Get-Item (Join-Path $Folder 'cockpit-mcp.exe')).Length, (Get-Item (Join-Path $Folder 'cockpit-update.exe')).Length)
}

function Get-FolderSnapshot([string]$Folder) {
    $snapshot = @{}
    foreach ($item in Get-ChildItem $Folder -Recurse -File -Force) {
        $snapshot[$item.FullName.Substring($Folder.Length + 1)] = '{0}|{1}' -f $item.Length, $item.LastWriteTimeUtc.Ticks
    }
    $snapshot
}

if (-not $Setup -and ($Pruefung -or $SetupVersion)) { throw '-Pruefung und -SetupVersion gelten nur zusammen mit -Setup.' }
if ($Setup) {
    if ($PSBoundParameters.ContainsKey('Configuration') -and $Configuration -ne 'Release') { throw '-Setup baut immer Release.' }
    $Configuration = 'Release'
    if ($SetupVersion -and $SetupVersion -notmatch '^\d+\.\d+\.\d+$') { throw ('-SetupVersion braucht die Form x.y.z, nicht „{0}“.' -f $SetupVersion) }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK nicht gefunden. Installieren: winget install Microsoft.DotNet.SDK.10'
}
$sdks = @(dotnet --list-sdks)
if (-not ($sdks | Where-Object { $_ -match '^10\.' })) {
    Write-Host "Gefundene SDKs:`n$($sdks -join "`n")"
    throw '.NET SDK 10 fehlt. Installieren: winget install Microsoft.DotNet.SDK.10'
}
if ($Setup) { Initialize-NativeTools }

Write-Host "Baue $solution ($Configuration) …" -ForegroundColor Cyan
dotnet build $solution -c $Configuration -nologo
if ($LASTEXITCODE -ne 0) { throw "Build fehlgeschlagen ($LASTEXITCODE)" }

if (-not $NoTest) {
    Write-Host 'Starte Tests …' -ForegroundColor Cyan
    dotnet test $solution -c $Configuration --no-build -nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests fehlgeschlagen ($LASTEXITCODE)" }
}

if ($Setup) {
    $appProject = Join-Path $root 'src\ClaudeCockpit.App\ClaudeCockpit.App.csproj'
    $starterProject = Join-Path $root 'src\ClaudeCockpit.Starter\ClaudeCockpit.Starter.csproj'
    $statusLineProject = Join-Path $root 'src\ClaudeCockpit.StatusLine\ClaudeCockpit.StatusLine.csproj'
    $mcpProject = Join-Path $root 'src\ClaudeCockpit.Mcp\ClaudeCockpit.Mcp.csproj'
    $handoverProject = Join-Path $root 'src\ClaudeCockpit.Handover\ClaudeCockpit.Handover.csproj'
    $updaterProject = Join-Path $root 'src\ClaudeCockpit.Updater\ClaudeCockpit.Updater.csproj'
    $installerProject = Join-Path $root 'installer\ClaudeCockpit.Installer.proj'
    $publish = Join-Path $root 'artifacts\publish'

    $version = $SetupVersion
    $versionProps = @(if ($SetupVersion) { "-p:Version=$SetupVersion" })
    if (-not $version) {
        $version = (dotnet msbuild $appProject -getProperty:Version -nologo | Select-Object -Last 1).Trim()
        if ($LASTEXITCODE -ne 0 -or $version -notmatch '^\d+\.\d+\.\d+$') { throw ('Version aus Directory.Build.props nicht lesbar („{0}“).' -f $version) }
    }

    Write-Host "Veröffentliche nach $publish …" -ForegroundColor Cyan
    if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
    foreach ($project in 'App', 'Core', 'Pty', 'Starter', 'StatusLine', 'Handover', 'Mcp', 'Updater') {
        foreach ($sub in 'obj\Release', 'bin\Release') {
            $dir = Join-Path $root "src\ClaudeCockpit.$project\$sub"
            if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
        }
    }
    dotnet publish $appProject -c Release -r win-x64 --self-contained -o $publish -p:DebugType=none -p:DebugSymbols=false -p:PublishReferencesDocumentationFiles=false @versionProps -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish des Cockpits fehlgeschlagen ($LASTEXITCODE)" }
    Get-ChildItem (Join-Path $root 'src\ClaudeCockpit.Starter\obj\Release') -Directory -Recurse -Filter native -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force
    dotnet publish $starterProject -c Release -r win-x64 -o (Join-Path $publish 'bin') -p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false @versionProps -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish des Starters fehlgeschlagen ($LASTEXITCODE)" }
    Get-ChildItem (Join-Path $root 'src\ClaudeCockpit.StatusLine\obj\Release') -Directory -Recurse -Filter native -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force
    dotnet publish $statusLineProject -c Release -r win-x64 -o $publish -p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false @versionProps -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish des Weiterleiters fehlgeschlagen ($LASTEXITCODE)" }
    $before = Get-FolderSnapshot $publish
    Get-ChildItem (Join-Path $root 'src\ClaudeCockpit.Handover\obj\Release') -Directory -Recurse -Filter native -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force
    dotnet publish $handoverProject -c Release -r win-x64 -o $publish -p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false @versionProps -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish des Übergabe-Programms fehlgeschlagen ($LASTEXITCODE)" }
    $after = Get-FolderSnapshot $publish
    $added = @($after.Keys | Where-Object { -not $before.ContainsKey($_) } | Sort-Object)
    $changed = @($after.Keys | Where-Object { $before.ContainsKey($_) -and $before[$_] -ne $after[$_] } | Sort-Object)
    if ($added.Count -ne 1 -or $added[0] -ne 'cockpit-handover.exe' -or $changed.Count -gt 0) {
        throw "Publish des Übergabe-Programms: neu nur cockpit-handover.exe erwartet.`n  neu: $($added -join ', ')`n  geändert: $($changed -join ', ')"
    }
    $before = Get-FolderSnapshot $publish
    Get-ChildItem (Join-Path $root 'src\ClaudeCockpit.Mcp\obj\Release') -Directory -Recurse -Filter native -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force
    dotnet publish $mcpProject -c Release -r win-x64 -o $publish -p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false @versionProps -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish des MCP-Servers fehlgeschlagen ($LASTEXITCODE)" }
    $after = Get-FolderSnapshot $publish
    $added = @($after.Keys | Where-Object { -not $before.ContainsKey($_) } | Sort-Object)
    $changed = @($after.Keys | Where-Object { $before.ContainsKey($_) -and $before[$_] -ne $after[$_] } | Sort-Object)
    if ($added.Count -ne 1 -or $added[0] -ne 'cockpit-mcp.exe' -or $changed.Count -gt 0) {
        throw "Publish des MCP-Servers: neu nur cockpit-mcp.exe erwartet.`n  neu: $($added -join ', ')`n  geändert: $($changed -join ', ')"
    }
    $before = Get-FolderSnapshot $publish
    Get-ChildItem (Join-Path $root 'src\ClaudeCockpit.Updater\obj\Release') -Directory -Recurse -Filter native -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force
    dotnet publish $updaterProject -c Release -r win-x64 -o $publish -p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false @versionProps -nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish des Hilfsprogramms fehlgeschlagen ($LASTEXITCODE)" }
    $after = Get-FolderSnapshot $publish
    $added = @($after.Keys | Where-Object { -not $before.ContainsKey($_) } | Sort-Object)
    $changed = @($after.Keys | Where-Object { $before.ContainsKey($_) -and $before[$_] -ne $after[$_] } | Sort-Object)
    if ($added.Count -ne 1 -or $added[0] -ne 'cockpit-update.exe' -or $changed.Count -gt 0) {
        throw "Publish des Hilfsprogramms: neu nur cockpit-update.exe erwartet.`n  neu: $($added -join ', ')`n  geändert: $($changed -join ', ')"
    }
    Test-PublishFolder $publish

    Write-Host 'Baue das Setup …' -ForegroundColor Cyan
    dotnet restore $installerProject -nologo
    if ($LASTEXITCODE -ne 0) { throw "Restore von Tools.InnoSetup fehlgeschlagen ($LASTEXITCODE)" }
    $iscc = (dotnet msbuild $installerProject -getProperty:InnoSetupCompiler -nologo | Select-Object -Last 1).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $iscc -or -not (Test-Path $iscc -PathType Leaf)) { throw ('ISCC.exe aus Tools.InnoSetup nicht gefunden („{0}“).' -f $iscc) }
    $iscc = [IO.Path]::GetFullPath($iscc)
    $hash = (Get-FileHash $iscc -Algorithm SHA256).Hash
    if ($hash -ne $IsccSha256) {
        throw "SHA-256 von ISCC.exe weicht ab: $hash statt $IsccSha256 (Spezifikation 3). Paket Tools.InnoSetup prüfen; kein Setup gebaut."
    }
    Write-Host "ISCC.exe geprüft: $iscc (SHA-256 $hash)"
    foreach ($dll in $IsccDllSha256.Keys) {
        $dllPath = Join-Path (Split-Path -Parent $iscc) $dll
        if (-not (Test-Path $dllPath -PathType Leaf)) { throw "$dll fehlt neben ISCC.exe: $dllPath" }
        $dllHash = (Get-FileHash $dllPath -Algorithm SHA256).Hash
        if ($dllHash -ne $IsccDllSha256[$dll]) {
            throw "SHA-256 von $dll weicht ab: $dllHash statt $($IsccDllSha256[$dll]) (Spezifikation 3). Paket Tools.InnoSetup prüfen; kein Setup gebaut."
        }
        Write-Host "$dll geprüft (SHA-256 $dllHash)"
    }
    $variant = if ($Pruefung) { '1' } else { '0' }
    dotnet msbuild $installerProject -t:BuildSetup "-p:AppVersion=$version" "-p:CockpitPublishDir=$publish" "-p:Pruefung=$variant" -nologo
    if ($LASTEXITCODE -ne 0) { throw "Setup fehlgeschlagen ($LASTEXITCODE)" }
    $name = if ($Pruefung) { "ClaudeCockpit-Pruefung-Setup-$version.exe" } else { "ClaudeCockpit-Setup-$version.exe" }
    $setupFile = Join-Path $root "artifacts\setup\$name"
    if (-not (Test-Path $setupFile -PathType Leaf)) { throw "Setup-Datei fehlt: $setupFile" }
    $item = Get-Item $setupFile
    Write-Host ('Setup: {0} ({1:N0} Bytes = {2:N1} MiB)' -f $item.FullName, $item.Length, ($item.Length / 1MB)) -ForegroundColor Green
}
Write-Host 'Fertig.' -ForegroundColor Green
