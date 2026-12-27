# A whole demonstration video, from the program to the finished files in Videos\Ripieno: video.ps1 crediti, video.ps1 importazione.
# First time: prepara.ps1. The script <name>.json says the pages to draw (shots), or the organ really imported for its
# pictures (library), and the music. Work files in %LocalAppData%\RipienoVideo\lavoro; the music and the import are made
# only when they are not there.
# -Organi: the folder of the organ packages the music is played on. -Set: the folder of the file that is imported.
# -SoloScatti: stops after the pictures. -Pagine 'schermi|registri 06': draws only these pages again, the others stay.
# -Lingua it: a guided film (07, 09-12) in this language only.
param([Parameter(Mandatory)][string]$Copione, [string]$Organi = 'E:\Organi Ripieno', [string]$Set = 'E:\Collaudo\video-importazione\Scaricati', [switch]$SoloScatti, [string]$Pagine = '', [ValidateSet('', 'it', 'en')][string]$Lingua = '')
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
if ($spec.film) {
    # A guided film (suonare): Ripieno's own window filmed while it plays, on a library under O: with the sets already imported
    # in «importato» and some pieces of Canti. make_film.py says the voices, has both films made and puts them together.
    $stage = Join-Path (Split-Path $Set) 'film'
    if (Test-Path 'O:\') { throw 'La lettera O: è già usata' }
    foreach ($language in 'it', 'en') {
        $organs = "$stage\$($spec.library.organs.$language)"; $songs = "$stage\$($spec.library.songs.$language)"
        New-Item -ItemType Directory -Force $organs, $songs, "$stage\Ripieno\$language" | Out-Null
        Get-ChildItem $songs -File | Remove-Item   # only ever filled here: the pieces and what the film before saved
        foreach ($package in $spec.library.packages) {
            $file = Get-Item -LiteralPath (Join-Path (Split-Path $Set) "importato\$package")
            foreach ($one in @($file) + (Get-ChildItem $file.Directory -Filter *.ripienoSuoniCache)) {
                if (-not (Test-Path -LiteralPath "$organs\$($one.Name)")) { New-Item -ItemType HardLink "$organs\$($one.Name)" -Target $one.FullName | Out-Null }
            }
        }
        # film.composition: an organ made of stops of those sets (plan, its name and its keyboards in each language), made once
        if ($made = $spec.film.composition) {
            $target = "$organs\$($made.name.$language).ripienoComposizione"
            if (-not (Test-Path -LiteralPath $target)) {
                $plan = Get-Content -Raw -Encoding UTF8 "$PSScriptRoot\$($made.plan)" | ConvertFrom-Json
                $plan.Name = $made.name.$language
                foreach ($source in $plan.Sources) { $source.Cache = Join-Path (Split-Path $Set) "importato\$($source.Cache)" }
                for ($i = 0; $i -lt $plan.Divisions.Count; $i++) { $plan.Divisions[$i].Name = $made.divisions.$language[$i] }
                $plan | ConvertTo-Json -Depth 9 | Set-Content -Encoding UTF8 "$work\piano-$language.json"
                & "$work\collaudo\RipienoCheck.exe" componi $target --piano "$work\piano-$language.json" | Out-Null
                Test-Exit 'Composizione'
            }
        }
        foreach ($song in $spec.film.songs.PSObject.Properties) {
            Copy-Item -LiteralPath "$repo\Canti\$($song.Name).cantoRipieno" "$songs\$(if ($language -eq 'it') { $song.Name } else { $song.Value }).cantoRipieno"
        }
        # film.files: other files of the repository seen in the archive (a score to open, video 09)
        foreach ($file in $spec.film.files.PSObject.Properties) { Copy-Item -LiteralPath "$repo\$($file.Name)" "$songs\$($file.Value.$language)" }
        # film.archive: the confirmed songs made by the pages of video 08 (video.ps1 canti first)
        if ($spec.film.archive) { Copy-Item "$(Join-Path (Split-Path $Set) 'libreria')\$($spec.library.songs.$language)\*.cantoRipieno" $songs }
    }
    & subst O: $stage
    Test-Exit 'Lettera del disco'
    try {
        & "$base\env\Scripts\python.exe" "$PSScriptRoot\make_film.py" "$PSScriptRoot\$Copione.json" --app "$work\app\Ripieno.exe" --library O:\ --work "$work\film\$Copione" --out $out $(if ($Lingua) { '--lang', $Lingua })
        Test-Exit 'Film'
    }
    finally { & subst O: /d }
    Write-Host "Fatto: $out"
    return
}
# One folder for each piece: the videos do not all play the same one
$pieceFolder = "$work\musica\$([IO.Path]::GetFileNameWithoutExtension($spec.music.midi))"
$music = "$pieceFolder\brano.wav"
$stage = if ($spec.library) { Join-Path (Split-Path $Set) 'libreria' }
# (each set in a folder of its own: a video shows only the organs of its own set)
$imported = if ($spec.library.file) { Join-Path (Split-Path $Set) "importato\$([IO.Path]::GetFileNameWithoutExtension($spec.library.file))" }
$import = $imported -and -not (Get-ChildItem "$imported\*.ripienoCache" -ErrorAction SilentlyContinue)
# library.composition: a plan of stops of more sets (those of its sources, already imported in «importato»), made by RipienoCheck
$composition = if ($spec.library.composition) { Join-Path (Split-Path $Set) "composizione\$($spec.name).ripienoComposizione" }
if ($import -or -not (Test-Path $music) -or ($composition -and -not (Test-Path $composition))) {
    & dotnet build "$repo\tools\OrganCheck" -c Release -o "$work\collaudo" -v q -clp:ErrorsOnly
    Test-Exit 'Compilazione di RipienoCheck'
}
if ($composition) {
    $plan = Get-Content -Raw -Encoding UTF8 "$PSScriptRoot\$($spec.library.composition)" | ConvertFrom-Json
    foreach ($source in $plan.Sources) { $source.Cache = Join-Path (Split-Path $Set) "importato\$($source.Cache)" }
    if (-not (Test-Path $composition)) {
        New-Item -ItemType Directory -Force (Split-Path $composition) | Out-Null
        $planFile = [IO.Path]::ChangeExtension($composition, '.piano.json')
        $plan | ConvertTo-Json -Depth 9 | Set-Content -Encoding UTF8 $planFile
        & "$work\collaudo\RipienoCheck.exe" componi $composition --piano $planFile
        Test-Exit 'Composizione'
    }
}
if (-not (Test-Path $music)) {
    $piece = $spec.music
    # (the organ of the piece is a package, or the composition the video is about)
    $played = if ($composition) { $composition } else { "$Organi\$($piece.organ)" }
    & "$work\collaudo\RipienoCheck.exe" play $played --midi "$repo\$($piece.midi)" --stops $piece.stops --mics all --livello --out "$pieceFolder" | Out-Null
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
        # (under O: for a composition: its page in the library says where it is kept)
        if ($env:RIPIENO_SCATTI_VIDEO) { $env:RIPIENO_CARTELLA_LAVORO = if ($composition) { "O:\Ripieno\$language" } else { "$work\cartella-lavoro\$language" } }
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
        if ($spec.library.score) { Copy-Item -LiteralPath "$repo\$($spec.library.score)" "$stage\$($folders[2])" }   # a score to import (video 08)
        if ($spec.library.file -and -not (Test-Path "$stage\$($folders[2])\$($spec.library.file)")) { New-Item -ItemType HardLink "$stage\$($folders[2])\$($spec.library.file)" -Target "$Set\$($spec.library.file)" | Out-Null }
    }
    # What goes into the library: the set imported, or the sources of the composition with the shared sounds beside them
    $packages = if ($composition) { $plan.Sources.Cache | ForEach-Object { Get-Item $_; Get-ChildItem (Split-Path $_) -Filter *.ripienoSuoniCache } } elseif ($imported) { Get-ChildItem $imported -File }
    if ($composition) { Get-ChildItem $stage -Filter *.ripienoComposizione | Remove-Item; Copy-Item $composition $stage }
    & subst $letter $stage
    Test-Exit 'Lettera del disco'
    try {
        $env:RIPIENO_SCATTI_VIDEO = "$letter\"
        # library.pages: which video the pages are for (importa, carica, generali, organo, composizione, canti); only the import shows the library still empty
        if ($spec.library.pages -eq 'importa') { Invoke-Shots '1920x1080' 'importa' }
        foreach ($folders in $names.Values) {
            $packages | ForEach-Object { New-Item -ItemType HardLink "$stage\$($folders[0])\$($_.Name)" -Target $_.FullName | Out-Null }
        }
        Invoke-Shots '1920x1080' $spec.library.pages
        if ($spec.clip -and -not $SoloScatti) {
            # A scene filmed in Ripieno's real window (video 08), on the organs linked for video 07 and the pages' own library
            & "$base\env\Scripts\python.exe" "$PSScriptRoot\make_film.py" "$PSScriptRoot\$Copione.json" --app "$work\app\Ripieno.exe" --library "$letter\" --organs (Join-Path (Split-Path $Set) 'film\Organi Ripieno') --work "$work\film\$Copione" --out $out
            Test-Exit 'Film'
        }
    }
    finally { & subst $letter /d; $env:RIPIENO_SCATTI_VIDEO = $env:RIPIENO_CARTELLA_LAVORO = $null }
}
if ($SoloScatti) { return }
& "$base\env\Scripts\python.exe" "$PSScriptRoot\make_video.py" "$PSScriptRoot\$Copione.json" --shots "$work\scatti" --music $music --out $out $(if ($spec.clip) { '--clip', "$work\film\$Copione" })
Test-Exit 'Montaggio'
Write-Host "Fatto: $out"
