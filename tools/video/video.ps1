# A whole demonstration video, from the program to the finished files in Videos\Ripieno: video.ps1 crediti, video.ps1 importazione.
# First time: prepara.ps1. The script <name>.json says the pages to draw (shots), or the organ really imported for its
# pictures (library), and the music. Work files in %LocalAppData%\RipienoVideo\lavoro; the music and the import are made
# only when they are not there.
# -Organi: the folder of the organ packages the music is played on. -Set: the folder of the file that is imported.
# -SoloScatti: stops after the pictures. -Pagine 'schermi|registri 06': draws only these pages again, the others stay.
param([Parameter(Mandatory)][string]$Copione, [string]$Organi = 'E:\Organi Ripieno', [string]$Set = 'E:\Collaudo\video-importazione\Scaricati', [switch]$SoloScatti, [string]$Pagine = '')
$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$base = Join-Path $env:LOCALAPPDATA 'RipienoVideo'
$work = Join-Path $base 'lavoro'
$out = Join-Path ([Environment]::GetFolderPath('MyVideos')) 'Ripieno'
New-Item -ItemType Directory -Force $work, $out | Out-Null
# A terminal opened before ffmpeg was installed does not see it yet: the PATH of the user, read again
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { $env:PATH += ';' + [Environment]::GetEnvironmentVariable('Path', 'User') }
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw 'Manca ffmpeg: esegui prima prepara.ps1' }
function Test-Exit([string]$what) { if ($LASTEXITCODE -ne 0) { throw "$what non riuscito" } }
$spec = Get-Content -Raw -Encoding UTF8 "$PSScriptRoot\$Copione.json" | ConvertFrom-Json

& dotnet build "$repo\src\Ripieno.Avalonia" -c Release -o "$work\app" -v q -clp:ErrorsOnly
Test-Exit 'Compilazione di Ripieno'
# One folder for each piece: the videos do not all play the same one
$pieceFolder = "$work\musica\$([IO.Path]::GetFileNameWithoutExtension($spec.music.midi))"
$music = "$pieceFolder\brano.wav"
$stage = if ($spec.library) { Join-Path (Split-Path $Set) 'libreria' }
# (each set in a folder of its own: a video shows only the organs of its own set)
$imported = if ($spec.library) { Join-Path (Split-Path $Set) "importato\$([IO.Path]::GetFileNameWithoutExtension($spec.library.file))" }
$import = $imported -and -not (Get-ChildItem "$imported\*.ripienoCache" -ErrorAction SilentlyContinue)
if ($import -or -not (Test-Path $music)) {
    & dotnet build "$repo\tools\OrganCheck" -c Release -o "$work\collaudo" -v q -clp:ErrorsOnly
    Test-Exit 'Compilazione di RipienoCheck'
}
if (-not (Test-Path $music)) {
    $piece = $spec.music
    & "$work\collaudo\RipienoCheck.exe" play "$Organi\$($piece.organ)" --midi "$repo\$($piece.midi)" --stops $piece.stops --mics all --livello --out "$pieceFolder" | Out-Null
    Test-Exit 'Musica'
}
if ($import) {
    & "$work\collaudo\RipienoCheck.exe" importa "$Set\$($spec.library.file)" --cache $imported | Out-Null
    Test-Exit 'Importazione'
}

# One picture run for both languages at the same time: each process keeps the variables it was started with
$env:RIPIENO_SCATTI_SCALA = '2'
$env:RIPIENO_SCATTI_PAGINE = $Pagine
function Invoke-Shots([string]$size, [string]$only) {
    $running = foreach ($language in 'it', 'en') {
        $env:RIPIENO_SCATTI_LINGUA = $language; $env:RIPIENO_SCATTI_MISURA = $size; $env:RIPIENO_SCATTI_SOLO = $only
        # A work folder for each language: they open the same organs at the same time
        if ($env:RIPIENO_SCATTI_VIDEO) { $env:RIPIENO_CARTELLA_LAVORO = "$work\cartella-lavoro\$language" }
        Start-Process "$work\app\Ripieno.exe" "--scatti `"$work\scatti\$language`"" -PassThru -WindowStyle Hidden
    }
    foreach ($shots in $running) {
        if (-not $shots.WaitForExit(900000)) { $shots.Kill(); Write-Warning "Scatti fermati dopo 900 s: $size $only" }
    }
}
foreach ($page in $spec.shots) { Invoke-Shots $page.size $page.only }
if ($spec.library) {
    # A library of its own under a drive letter, so that no organ and no folder of the user is seen: the pages before the
    # import on empty folders, then those after it with the packages really imported (hard links, no copy)
    $letter = 'O:'
    if (Test-Path "$letter\") { throw "La lettera $letter è già usata" }
    $names = @{ it = 'Organi Ripieno', 'Altri organi', 'Scaricati'; en = 'Ripieno organs', 'More organs', 'Downloads' }
    foreach ($folders in $names.Values) {
        $folders | ForEach-Object { New-Item -ItemType Directory -Force "$stage\$_" | Out-Null }
        Get-ChildItem "$stage\$($folders[0])" -File | Remove-Item   # links of the run before
        if (-not (Test-Path "$stage\$($folders[2])\$($spec.library.file)")) { New-Item -ItemType HardLink "$stage\$($folders[2])\$($spec.library.file)" -Target "$Set\$($spec.library.file)" | Out-Null }
    }
    & subst $letter $stage
    Test-Exit 'Lettera del disco'
    try {
        $env:RIPIENO_SCATTI_VIDEO = "$letter\"
        # library.pages: which video the pages are for (importa, carica, generali, organo); only the import shows the library still empty
        if ($spec.library.pages -eq 'importa') { Invoke-Shots '1920x1080' 'importa' }
        foreach ($folders in $names.Values) {
            Get-ChildItem $imported -File | ForEach-Object { New-Item -ItemType HardLink "$stage\$($folders[0])\$($_.Name)" -Target $_.FullName | Out-Null }
        }
        Invoke-Shots '1920x1080' $spec.library.pages
    }
    finally { & subst $letter /d; $env:RIPIENO_SCATTI_VIDEO = $env:RIPIENO_CARTELLA_LAVORO = $null }
}
if ($SoloScatti) { return }
& "$base\env\Scripts\python.exe" "$PSScriptRoot\make_video.py" "$PSScriptRoot\$Copione.json" --shots "$work\scatti" --music $music --out $out
Test-Exit 'Montaggio'
Write-Host "Fatto: $out"
