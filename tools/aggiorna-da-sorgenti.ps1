# Updates a Ripieno built on this PC to a newer version, from its sources (30 Dec 2026). Started by Ripieno itself ("Aggiorna
# ora", ProgramUpdate.BuildHere) for a program that lies in publish\app of its sources; by hand:
#   tools\aggiorna-da-sorgenti.ps1 -Versione 0.9.300
# The sources of that version are taken with git from the public repository into a folder of their own (<work folder>\sorgenti,
# kept for the next time) and built there with the same three commands of README.md: this folder of sources is not touched,
# and no ready-made Ripieno is downloaded. When it is built, the script waits for Ripieno to be closed; the new one then puts
# itself in the place of the old one, which is kept in "versione-precedente" (UpdateInstall).
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+(\.\d+){1,3}$')][string]$Versione,
    [string]$Programma = (Join-Path (Split-Path -Parent $PSScriptRoot) 'publish\app'),
    [string]$Lavoro = (Join-Path $env:LOCALAPPDATA 'Ripieno'),
    [string]$Repository = 'https://github.com/Ripieno-Organ/Ripieno'
)
$ErrorActionPreference = 'Stop'
$Host.UI.RawUI.WindowTitle = "Ripieno $Versione"

function Invoke-Step([string]$what, [scriptblock]$do) {
    Write-Host "`n=== $what" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    & $do
    if ($LASTEXITCODE -ne 0) { throw "$what`: failed (code $LASTEXITCODE), the error is in the lines above." }
}

try {
    $Programma = [IO.Path]::GetFullPath($Programma).TrimEnd('\')
    if (-not (Test-Path -LiteralPath (Join-Path $Programma 'Ripieno.exe'))) { throw "There is no Ripieno in $Programma" }
    foreach ($tool in 'git', 'dotnet') {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool was not found: see 'Building' in README.md." }
    }
    $sources = Join-Path $Lavoro 'sorgenti'
    # The same folder UpdateInstall.Staged names
    $built = Join-Path $Lavoro 'aggiornamento\programma'
    $tag = "refs/tags/v$Versione"

    Write-Host "Ripieno $Versione, built on this PC from $Repository"
    Write-Host 'It takes some minutes. You can go on using Ripieno: this window says when to close it.'

    Invoke-Step "Sources of $Versione" {
        if (-not (Test-Path -LiteralPath (Join-Path $sources '.git'))) { git init --quiet $sources }
        git -C $sources fetch --quiet --depth 1 $Repository $tag
        if ($LASTEXITCODE -eq 0) { git -C $sources -c advice.detachedHead=false checkout --quiet --force FETCH_HEAD }
    }
    Invoke-Step 'Audio engine and 3D renderer (Rust)' { & (Join-Path $sources 'tools\build-native.ps1') }
    Invoke-Step 'PortAudio' { cmd /c "`"$(Join-Path $sources 'src\Ripieno.Avalonia\Native\build-portaudio.cmd')`"" }
    Invoke-Step 'Ripieno' { & (Join-Path $sources 'tools\publish-app.ps1') -Target $built }

    $new = Join-Path $built 'Ripieno.exe'
    # From the window's own thread nothing is closed: the user does it when they want
    $old = Join-Path $Programma 'Ripieno.exe'
    $said = $false
    while (Get-Process -Name 'Ripieno' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $old }) {
        if (-not $said) {
            Write-Host "`nReady. Close Ripieno: it opens again as $Versione." -ForegroundColor Green
            [Console]::Beep()
            $said = $true
        }
        Start-Sleep -Seconds 1
    }
    # It opens the new Ripieno by itself when it has done. Not -Wait: that would wait for the Ripieno it opens to be closed too
    $p = Start-Process $new -ArgumentList '--completa-aggiornamento', "`"$Programma`"" -PassThru
    $null = $p.Handle   # without it Windows PowerShell does not know the exit code
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { throw "The new version could not take the place of the old one (code $($p.ExitCode))." }
    Write-Host "`nDone." -ForegroundColor Green
}
catch {
    Write-Host "`n$($_.Exception.Message)" -ForegroundColor Red
    Write-Host 'The Ripieno you have was not changed.'
    [void](Read-Host 'Press Enter to close')
    exit 1
}
