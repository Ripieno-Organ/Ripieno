# Pubblica Ripieno in publish\app: Ripieno.exe (Avalonia, dal 19 Nov 2026; il vecchio WPF non si
# pubblica piu' dal 20 Nov), un solo file senza .NET dentro, + dotnet\ accanto + Resources, Themes, ImpulseResponses, OCR.
#   tools\publish-app.ps1          pubblica e basta
#   tools\publish-app.ps1 -Zip     pubblica e rifa' publish\Ripieno-app.zip
# Si pubblica prima in una cartella locale (la condivisione di rete copiava in modo incompleto) e si aggiorna publish\app
# solo dopo aver controllato che ci siano tutti i file.
#
# Veloce di proposito (13 Nov 2026, utente: «la compilazione deve essere veloce se no passa la voglia di fare modifiche»):
# - .NET non sta piu' dentro l'exe (era 150 MB da reimpacchettare ogni volta): Ripieno.exe lo cerca SOLO in dotnet\ accanto
#   a se' (AppHostRelativeDotNet), copiato qui una volta sola e rifatto solo quando cambia la versione di .NET. Nessun PC
#   deve installare niente, come prima.
# - la cartella di lavoro resta da una volta all'altra e publish\app riceve solo i file cambiati (robocopy).
#   tools\publish-app.ps1 -Target X  pubblica in un'altra cartella (prove)
param([switch]$Zip, [string]$Target)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
# One work folder per source folder: a worktree of an older version published into the same one left its native DLL
# behind for the main folder, and Ripieno found an engine of the wrong ABI (11 Dec 2026)
$rootTag = [BitConverter]::ToString([Security.Cryptography.SHA1]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($root.ToLowerInvariant()))).Replace('-', '').Substring(0, 8)
$work = Join-Path $env:TEMP ('ripieno-publish-' + $rootTag)
$target = if ($Target) { [IO.Path]::GetFullPath($Target) } else { Join-Path $root 'publish\app' }
$layout = 'solo-avalonia-3'   # what $work holds: a different value empties it once (-2 had .NET inside, -3: HelixToolkit/SharpDX DLLs gone, 1 Dec 2026)

# Only a Ripieno started from this very folder holds its files
if (Get-Process -Name 'Ripieno' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($target, [StringComparison]::OrdinalIgnoreCase) }) {
    throw "Ripieno e' aperto da $target`: chiudilo, altrimenti non si puo' aggiornare."
}

# Two sessions publishing at once shared $work and one emptied it under the other (13 Nov 2026): one at a time
$mutex = New-Object System.Threading.Mutex($false, 'Global\RipienoPublishApp')
if (-not $mutex.WaitOne(0)) { Write-Host 'Un''altra pubblicazione e'' in corso: aspetto che finisca...'; [void]$mutex.WaitOne() }
try {

$layoutFile = Join-Path $work 'pubblicazione.txt'
if ((Test-Path $work) -and -not ((Test-Path $layoutFile) -and (Get-Content $layoutFile -Raw).Trim() -eq $layout)) {
    Remove-Item $work -Recurse -Force
}
# The .NET major version comes from the program's TargetFramework (net10.0 -> 10): the runtime beside the exe follows it
$tfm = [regex]::Match((Get-Content (Join-Path $root 'src\Ripieno.Avalonia\Ripieno.Avalonia.csproj') -Raw),
    '<TargetFramework>(net(\d+)\.0)</TargetFramework>')
if (-not $tfm.Success) { throw 'TargetFramework di Ripieno non trovato' }
$net = $tfm.Groups[2].Value

# .NET SDK fault (seen on 9): when the exe is up to date its bundling step is skipped and the publish "incremental clean" then takes
# the loose files (Themes\LEGGIMI.txt, the Hauptwerk dictionary, the impulse responses) for leftovers and deletes them.
# Without the list of the previous publish it has nothing to delete (stale files are handled by robocopy /MIR below).
# Only the Avalonia program is built and published (user, 21 Nov 2026: "ti avevo detto di non compilare wpf"): its own project
# brings the loose files (Resources, Themes, OCR, ImpulseResponses, Organi demo, the native DLLs). Its exe is Ripieno.exe.
function Publish-Avalonia {
    # .NET SDK fault: with the exe up to date its bundling is skipped and the "incremental clean" deletes the loose files
    # when it finds the list of the previous publish; without that list it has nothing to delete (stale files go with robocopy /MIR)
    Get-ChildItem (Join-Path $root 'src\Ripieno.Avalonia\obj\Release') -Recurse -Filter 'PublishOutputs.*.txt' -File -ErrorAction SilentlyContinue |
        Remove-Item -Force
    dotnet publish (Join-Path $root 'src\Ripieno.Avalonia') -c Release -r win-x64 --self-contained false `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false `
        -p:AppHostDotNetSearch=AppRelative -p:AppHostRelativeDotNet=dotnet -o $work
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish di Ripieno Avalonia e'' fallito' }
    Set-Content $layoutFile $layout
}
Publish-Avalonia
if (-not (Test-Path (Join-Path $work 'Themes\LEGGIMI.txt')) -or -not (Test-Path (Join-Path $work 'Resources\HwObjectsAttributesDict.txt'))) {
    Write-Host 'Mancano file sciolti nella cartella di lavoro: la rifaccio da vuota...'
    Remove-Item $work -Recurse -Force
    Publish-Avalonia
}
# Debug symbols (libSkiaSharp.pdb alone is 80 MB) are no use beside the program
Get-ChildItem $work -Filter '*.pdb' -File | Remove-Item -Force
# onnxruntime*.lib are link libraries for C compilers, of no use to run Ripieno
Get-ChildItem $work -Filter '*.lib' -File | Remove-Item -Force
# RtAudio is no longer used by the program (9 Dec 2026): the copy an older publish left in the work folder goes
Remove-Item (Join-Path $work 'rtaudio.dll') -Force -ErrorAction SilentlyContinue

# The old keyboards in perspective (~85 MB of pictures) are gone since 28 Nov 2026: the kits are drawn live by the 3D and
# shown elsewhere by small JPEGs inside the exe (PerspectiveSnaps). Their folders are taken out of earlier publishes.
foreach ($dir in $work, $target) {
    Get-ChildItem (Join-Path $dir 'Resources') -Directory -Filter 'tastiere-prospettiva*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
}

# .NET beside the exe: the newest $net.0 runtime of this PC (Avalonia needs only Microsoft.NETCore.App since the WPF left, 25 Nov 2026)
$runtimes = dotnet --list-runtimes
$version = $runtimes | ForEach-Object { if ($_ -match "^Microsoft\.NETCore\.App ($net\.0\.\d+) \[(.+)\]$") { $Matches[1] } } |
    Sort-Object { [version]$_ } | Select-Object -Last 1
if (-not $version) { throw "Su questo PC manca il runtime .NET $net (Microsoft.NETCore.App $net.0)" }
$dotnetHome = Split-Path -Parent (Get-Command dotnet).Source
$dotnet = Join-Path $target 'dotnet'
$dotnetStamp = Join-Path $dotnet 'versione.txt'
if (-not ((Test-Path $dotnetStamp) -and (Get-Content $dotnetStamp -Raw).Trim() -eq $version)) {
    Write-Host ".NET $version accanto all'exe (una volta sola per versione)..."
    if (Test-Path $dotnet) { Remove-Item $dotnet -Recurse -Force }
    foreach ($part in "host\fxr\$version", "shared\Microsoft.NETCore.App\$version") {
        New-Item -ItemType Directory -Force (Join-Path $dotnet $part) | Out-Null
        Copy-Item (Join-Path $dotnetHome "$part\*") (Join-Path $dotnet $part) -Recurse
    }
    foreach ($text in 'LICENSE.txt', 'ThirdPartyNotices.txt') {
        if (Test-Path (Join-Path $dotnetHome $text)) { Copy-Item (Join-Path $dotnetHome $text) $dotnet }
    }
    Set-Content $dotnetStamp $version
}

# Controllo: tutto cio' che deve esserci
$expectedIr = (Get-ChildItem (Join-Path $root 'assets\ImpulseResponses') -File).Count
$missing = @()
foreach ($exe in 'Ripieno.exe') { if (-not (Test-Path (Join-Path $work $exe))) { $missing += $exe } }
foreach ($dll in 'portaudio.dll', 'ripieno_audio.dll') { if (-not (Test-Path (Join-Path $work $dll))) { $missing += $dll } }
# Only the Hauptwerk attribute dictionary is left since the editor (and its 3 other files) moved out on 12 Nov
if (-not (Test-Path (Join-Path $work 'Resources\HwObjectsAttributesDict.txt'))) { $missing += 'Resources\HwObjectsAttributesDict.txt' }
if (@(Get-ChildItem (Join-Path $work 'Themes') -File -ErrorAction SilentlyContinue).Count -lt 1) { $missing += 'Themes' }
# Every look is a theme file since 12 Dec 2026 (ThemeFiles): without them Ripieno would draw one plain theme. All of
# them, beside the exe: the single-file bundle once swallowed two pictures of a special set (ExcludeFromSingleFile now)
# a theme picture deleted from the sources stays in the work folder (the publish only adds and overwrites): taken away
# here, before the count below (12 Dec 2026: the two old knobs of Noce gotico)
$themeSource = Join-Path $root 'src\Ripieno.Avalonia\Themes'
# the folder's own full name, not $work joined: on a PC whose temp folder is written short (GABRIE~1.BAS) the two differ
# in length, every file looked deleted from the sources and all the themes were taken away (13 Dec 2026)
$themesWork = (Get-Item -LiteralPath (Join-Path $work 'Themes')).FullName
Get-ChildItem -LiteralPath $themesWork -File -Recurse -ErrorAction SilentlyContinue |
    Where-Object { -not (Test-Path -LiteralPath (Join-Path $themeSource $_.FullName.Substring($themesWork.Length + 1))) } |
    ForEach-Object { Write-Host "Tolto dalla cartella di lavoro: $($_.FullName)"; Remove-Item $_.FullName -Force }
$themeFiles = @(Get-ChildItem (Join-Path $root 'src\Ripieno.Avalonia\Themes') -File -Recurse).Count
$themesOut = @(Get-ChildItem (Join-Path $work 'Themes') -File -Recurse -ErrorAction SilentlyContinue).Count
if ($themesOut -ne $themeFiles) { $missing += "Themes ($themesOut file di $themeFiles)" }
# The language files (Languages): one deleted from the sources goes, all the others must be there
$languageSource = Join-Path $root 'src\Ripieno.Core\Localization'
Get-ChildItem (Join-Path $work 'Lingue') -File -ErrorAction SilentlyContinue |
    Where-Object { -not (Test-Path -LiteralPath (Join-Path $languageSource $_.Name)) } | Remove-Item -Force
foreach ($file in Get-ChildItem $languageSource -File | Where-Object { $_.Extension -in '.json', '.txt' }) {
    if (-not (Test-Path (Join-Path $work "Lingue\$($file.Name)"))) { $missing += "Lingue\$($file.Name)" }
}
foreach ($kind in 'Stops', 'Backgrounds', 'Keyboards', 'Pedalboards', 'Special') {
    if (@(Get-ChildItem (Join-Path $work "Themes\$kind") -Filter 'theme.json' -File -Recurse -ErrorAction SilentlyContinue).Count -lt 1) { $missing += "Themes\$kind" }
}
$ir = @(Get-ChildItem (Join-Path $work 'ImpulseResponses') -File -ErrorAction SilentlyContinue).Count
if ($ir -ne $expectedIr) { $missing += "ImpulseResponses ($ir di $expectedIr)" }
# PaddleOCR models: the words of scanned hymns are read again with them
if (@(Get-ChildItem (Join-Path $work 'OCR') -Filter '*.onnx' -File -ErrorAction SilentlyContinue).Count -lt 2) { $missing += 'OCR (2 modelli PaddleOCR)' }
# Audiveris left the program on 18 Nov 2026: the folder an older publish put in the work folder goes (robocopy /MIR then
# takes it out of publish\app too)
$oldOmr = Join-Path $work 'omr'
if (Test-Path $oldOmr) { Remove-Item $oldOmr -Recurse -Force }
foreach ($part in "host\fxr\$version\hostfxr.dll", "shared\Microsoft.NETCore.App\$version\coreclr.dll") {
    if (-not (Test-Path (Join-Path $dotnet $part))) { $missing += "dotnet\$part" }
}
if ($missing.Count -gt 0) { throw "Pubblicazione incompleta, publish\app non aggiornata. Mancano: $($missing -join ', ')" }

# Only what changed is copied; what is no longer published goes away; dotnet\ is looked after above
New-Item -ItemType Directory -Force $target | Out-Null
robocopy $work $target /MIR /XD (Join-Path $target 'dotnet') /XF pubblicazione.txt /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copia in publish\app non riuscita (robocopy $LASTEXITCODE)" }
# robocopy's 1-7 mean done (files copied, old ones removed): the script must not end with them as if it had failed
$global:LASTEXITCODE = 0

# Started once with no window (it draws the icon and closes): proves the exe finds .NET in dotnet\
$p = Start-Process (Join-Path $target 'Ripieno.exe') -ArgumentList '--prova-avvio' -PassThru -Wait
if ($p.ExitCode -ne 0) { throw "Ripieno.exe (Avalonia) non parte (codice $($p.ExitCode))" }
# The words of scans: PaddleOCR on ONNX Runtime must start with Ripieno's own DLLs, not Windows' (24 Nov 2026)
$p = Start-Process (Join-Path $target 'Ripieno.exe') -ArgumentList '--prova-ocr' -PassThru -Wait
if ($p.ExitCode -ne 0) { throw "Ripieno.exe non avvia la lettura delle parole (PaddleOCR, codice $($p.ExitCode)): controlla onnxruntime.dll e msvcp140.dll" }

$appVersion = ([xml](Get-Content (Join-Path $root 'src\Ripieno.Avalonia\Ripieno.Avalonia.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Host "Pubblicato Ripieno $appVersion in $target (.NET $version, $ir risposte all'impulso)"

if ($Zip) {
    $zipPath = Join-Path $root 'publish\Ripieno-app.zip'
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $target '*') -DestinationPath $zipPath
    Write-Host "Zip: $zipPath"
}

}
finally { $mutex.ReleaseMutex() }
