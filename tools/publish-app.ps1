# Publishes Ripieno into publish\app: Ripieno.exe (Avalonia), a single file without .NET inside, + dotnet\ beside it + Resources,
# Themes, ImpulseResponses, OCR. The native libraries must have been built before (see "Building" in README.md): checked first.
#   tools\publish-app.ps1            publish only
#   tools\publish-app.ps1 -Zip       publish and make publish\Ripieno-app.zip again
#   tools\publish-app.ps1 -Target X  publish into another folder (trials)
# It publishes into a local work folder first (a network share copied incompletely); publish\app is updated only after
# checking that every file is there.
#
# Fast on purpose (13 Nov 2026, user: the build must be quick, or one loses the wish to change things):
# - .NET is not inside the exe (150 MB to pack again every time): Ripieno.exe looks for it ONLY in dotnet\ beside itself
#   (AppHostRelativeDotNet), copied here once and again only when the .NET version changes. No PC has to install anything.
# - the work folder is kept from one time to the next, and publish\app receives only the changed files (robocopy).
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
    throw "Ripieno is running from $target`: close it, or it cannot be updated."
}

# What must be there before starting, all told at once with what to run (27 Dec 2026, VPO-Forum: who builds from the public
# sources, where the native libraries are not kept, found no publish\app and did not understand why)
$needed = @()
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { $needed += 'the .NET SDK (dotnet): https://dotnet.microsoft.com/download' }
foreach ($dll in 'src\Ripieno.Player.Engine\Native\ripieno_audio.dll', 'src\Ripieno.Avalonia\Native\ripieno_3d.dll') {
    if (-not (Test-Path (Join-Path $root $dll))) { $needed += "$dll`: run tools\build-native.ps1" }
}
$dll = 'src\Ripieno.Avalonia\Native\portaudio.dll'
if (-not (Test-Path (Join-Path $root $dll))) { $needed += "$dll`: run src\Ripieno.Avalonia\Native\build-portaudio.cmd" }
if ($needed.Count -gt 0) { throw "Ripieno cannot be published yet. Missing:`n  - $($needed -join "`n  - ")`nSee 'Building' in README.md." }

# A Ripieno stopped by hand to be updated left its mark (LastSession): not a crash, the next start must not ask about it
Remove-Item -LiteralPath (Join-Path $env:APPDATA 'Ripieno\sessione.json') -Force -ErrorAction SilentlyContinue

# Two sessions publishing at once shared $work and one emptied it under the other (13 Nov 2026): one at a time
$mutex = New-Object System.Threading.Mutex($false, 'Global\RipienoPublishApp')
if (-not $mutex.WaitOne(0)) { Write-Host 'Another publish is running: waiting for it to finish...'; [void]$mutex.WaitOne() }
try {

$layoutFile = Join-Path $work 'pubblicazione.txt'
if ((Test-Path $work) -and -not ((Test-Path $layoutFile) -and (Get-Content $layoutFile -Raw).Trim() -eq $layout)) {
    Remove-Item $work -Recurse -Force
}
# The .NET major version comes from the program's TargetFramework (net10.0 -> 10): the runtime beside the exe follows it
$tfm = [regex]::Match((Get-Content (Join-Path $root 'src\Ripieno.Avalonia\Ripieno.Avalonia.csproj') -Raw),
    '<TargetFramework>(net(\d+)\.0)</TargetFramework>')
if (-not $tfm.Success) { throw 'TargetFramework of Ripieno not found' }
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
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed: the error is in the lines above. publish\app was not updated.' }
    Set-Content $layoutFile $layout
}
Publish-Avalonia
if (-not (Test-Path (Join-Path $work 'Themes\LEGGIMI.txt')) -or -not (Test-Path (Join-Path $work 'Resources\HwObjectsAttributesDict.txt'))) {
    Write-Host 'Loose files are missing in the work folder: making it again from empty...'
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
if (-not $version) { throw "The .NET $net runtime (Microsoft.NETCore.App $net.0) is missing on this PC" }
$dotnetHome = Split-Path -Parent (Get-Command dotnet).Source
$dotnet = Join-Path $target 'dotnet'
$dotnetStamp = Join-Path $dotnet 'versione.txt'
if (-not ((Test-Path $dotnetStamp) -and (Get-Content $dotnetStamp -Raw).Trim() -eq $version)) {
    Write-Host ".NET $version beside the exe (once per version)..."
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

# Check: everything that must be there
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
    ForEach-Object { Write-Host "Taken out of the work folder: $($_.FullName)"; Remove-Item $_.FullName -Force }
$themeFiles = @(Get-ChildItem (Join-Path $root 'src\Ripieno.Avalonia\Themes') -File -Recurse).Count
$themesOut = @(Get-ChildItem (Join-Path $work 'Themes') -File -Recurse -ErrorAction SilentlyContinue).Count
if ($themesOut -ne $themeFiles) { $missing += "Themes ($themesOut files of $themeFiles)" }
# The language files (Languages): one deleted from the sources goes, all the others must be there
$languageSource = Join-Path $root 'src\Ripieno.Core\Localization'
Get-ChildItem (Join-Path $work 'Lingue') -File -ErrorAction SilentlyContinue |
    Where-Object { -not (Test-Path -LiteralPath (Join-Path $languageSource $_.Name)) } | Remove-Item -Force
foreach ($file in Get-ChildItem $languageSource -File | Where-Object { $_.Extension -in '.json', '.txt' }) {
    if (-not (Test-Path (Join-Path $work "Lingue\$($file.Name)"))) { $missing += "Lingue\$($file.Name)" }
}
# The pieces of the first start (ShippedCanti): one deleted from the sources goes, all the others must be there
$pieceSource = Join-Path $root 'Canti'
Get-ChildItem (Join-Path $work 'Canti') -File -ErrorAction SilentlyContinue |
    Where-Object { -not (Test-Path -LiteralPath (Join-Path $pieceSource $_.Name)) } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
$pieces = @(Get-ChildItem $pieceSource -File | Where-Object { $_.Extension -in '.cantoRipieno', '.pdf', '.txt' })
$piecesOut = @($pieces | Where-Object { Test-Path -LiteralPath (Join-Path $work "Canti\$($_.Name)") }).Count
if ($pieces.Count -eq 0 -or $piecesOut -ne $pieces.Count) { $missing += "Canti ($piecesOut files of $($pieces.Count))" }
foreach ($kind in 'Stops', 'Backgrounds', 'Keyboards', 'Pedalboards', 'Special') {
    if (@(Get-ChildItem (Join-Path $work "Themes\$kind") -Filter 'theme.json' -File -Recurse -ErrorAction SilentlyContinue).Count -lt 1) { $missing += "Themes\$kind" }
}
$ir = @(Get-ChildItem (Join-Path $work 'ImpulseResponses') -File -ErrorAction SilentlyContinue).Count
if ($ir -ne $expectedIr) { $missing += "ImpulseResponses ($ir of $expectedIr)" }
# PaddleOCR models: the words of scanned hymns are read again with them
if (@(Get-ChildItem (Join-Path $work 'OCR') -Filter '*.onnx' -File -ErrorAction SilentlyContinue).Count -lt 2) { $missing += 'OCR (2 PaddleOCR models)' }
# Audiveris left the program on 18 Nov 2026: the folder an older publish put in the work folder goes (robocopy /MIR then
# takes it out of publish\app too)
$oldOmr = Join-Path $work 'omr'
if (Test-Path $oldOmr) { Remove-Item $oldOmr -Recurse -Force }
foreach ($part in "host\fxr\$version\hostfxr.dll", "shared\Microsoft.NETCore.App\$version\coreclr.dll") {
    if (-not (Test-Path (Join-Path $dotnet $part))) { $missing += "dotnet\$part" }
}
if ($missing.Count -gt 0) { throw "Incomplete publish, publish\app was not updated. Missing: $($missing -join ', ')" }

# Only what changed is copied; what is no longer published goes away; dotnet\ is looked after above
New-Item -ItemType Directory -Force $target | Out-Null
robocopy $work $target /MIR /XD (Join-Path $target 'dotnet') /XF pubblicazione.txt /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copy into publish\app failed (robocopy $LASTEXITCODE)" }
# robocopy's 1-7 mean done (files copied, old ones removed): the script must not end with them as if it had failed
$global:LASTEXITCODE = 0

# What the program is made of, for the update that will replace it (UpdateInstall takes away what a newer version no longer has)
$inTarget = (Get-Item -LiteralPath $target).FullName
$programFiles = @(Get-ChildItem -LiteralPath $inTarget -File -Recurse | ForEach-Object { $_.FullName.Substring($inTarget.Length + 1) } |
    Where-Object { $_ -notlike 'versione-*' -and $_ -ne 'file-del-programma.txt' }) + 'file-del-programma.txt'
[IO.File]::WriteAllLines((Join-Path $inTarget 'file-del-programma.txt'), [string[]]$programFiles)

# Started once with no window (it draws the icon and closes): proves the exe finds .NET in dotnet\
$p = Start-Process (Join-Path $target 'Ripieno.exe') -ArgumentList '--prova-avvio' -PassThru -Wait
if ($p.ExitCode -ne 0) { throw "Ripieno.exe does not start (code $($p.ExitCode))" }
# The words of scans: PaddleOCR on ONNX Runtime must start with Ripieno's own DLLs, not Windows' (24 Nov 2026)
$p = Start-Process (Join-Path $target 'Ripieno.exe') -ArgumentList '--prova-ocr' -PassThru -Wait
if ($p.ExitCode -ne 0) { throw "Ripieno.exe cannot start the reading of words (PaddleOCR, code $($p.ExitCode)): check onnxruntime.dll and msvcp140.dll" }

$appVersion = ([xml](Get-Content (Join-Path $root 'src\Ripieno.Avalonia\Ripieno.Avalonia.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Host "Ripieno $appVersion published in $target (.NET $version, $ir impulse responses)"

if ($Zip) {
    $zipPath = Join-Path $root 'publish\Ripieno-app.zip'
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $target '*') -DestinationPath $zipPath
    Write-Host "Zip: $zipPath"
}

}
finally { $mutex.ReleaseMutex() }
