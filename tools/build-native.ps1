# Compila il motore audio nativo (native\ripieno-audio, Rust) e mette ripieno_audio.dll in
# src\Ripieno.Player.Engine\Native, da dove la prendono i progetti .NET.
#   tools\build-native.ps1
# Serve Rust (toolchain x86_64-pc-windows-gnu: ha il suo linker, non serve Visual Studio). Viene cercato, nell'ordine:
#   la variabile RIPIENO_CARGO (percorso di cargo.exe), il PATH, %USERPROFILE%\.cargo\bin,
#   <disco>:\MyData\*\Programmazione\rust\<versione>\bin su ogni disco (una copia senza installazione: C: in ufficio,
#   E:\MyData\Casa\... sul PC di casa da 16 GB), la versione piu' nuova per prima.
# La cartella di compilazione sta sul disco locale: sulla condivisione di rete Rust e' lentissimo.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$candidates = @($env:RIPIENO_CARGO, (Get-Command cargo -ErrorAction SilentlyContinue).Source, (Join-Path $env:USERPROFILE '.cargo\bin\cargo.exe'))
$candidates += Get-PSDrive -PSProvider FileSystem | ForEach-Object {
        Get-ChildItem (Join-Path $_.Root 'MyData\*\Programmazione\rust\*') -Directory -ErrorAction SilentlyContinue } |
    Sort-Object { $v = $null; if ([version]::TryParse($_.Name, [ref]$v)) { $v } else { [version]'0.0' } } -Descending |
    ForEach-Object { Join-Path $_.FullName 'bin\cargo.exe' }
$cargo = $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $cargo) { throw 'Rust non trovato su questo PC (cargo.exe): vedi l''inizio di tools\build-native.ps1' }

# rustc and the linker are found beside cargo
$env:PATH = (Split-Path -Parent $cargo) + ';' + $env:PATH
# The 3D renderer's Windows bindings need an import-library tool; the one shipped with the gnu toolchain wants GNU «as»,
# which a copy without installation lacks. LLVM's works alone: it is llvm-ar.exe of Rust's «llvm-tools» component
# (static.rust-lang.org/dist/llvm-tools-<version>-x86_64-pc-windows-gnu.tar.xz) copied as llvm-dlltool.exe beside rust-lld.
$dlltool = Join-Path (Split-Path -Parent (Split-Path -Parent $cargo)) 'lib\rustlib\x86_64-pc-windows-gnu\bin\llvm-dlltool.exe'
# Libraries made by it must be linked by LLVM's linker (rust-lld, already beside it): GNU ld links them without a word and
# the program then dies at its first line (27 Nov 2026).
$lld = Join-Path (Split-Path -Parent $dlltool) 'rust-lld.exe'
$flags3d = if (Test-Path $dlltool) { "-C dlltool=$dlltool -C linker=$lld -C linker-flavor=ld.lld" } else { '' }
$env:CARGO_TARGET_DIR =Join-Path $env:LOCALAPPDATA 'Ripieno\native-target'
& $cargo build --release --manifest-path (Join-Path $root 'native\ripieno-audio\Cargo.toml')
if ($LASTEXITCODE -ne 0) { throw 'cargo build e'' fallito' }

$to = Join-Path $root 'src\Ripieno.Player.Engine\Native'
New-Item -ItemType Directory -Force $to | Out-Null
Copy-Item (Join-Path $env:CARGO_TARGET_DIR 'release\ripieno_audio.dll') $to -Force
$dll = Get-Item (Join-Path $to 'ripieno_audio.dll')
Write-Host ("ripieno_audio.dll: {0:N0} KB in {1}" -f ($dll.Length / 1KB), $to)
# The 3D renderer (native\ripieno-3d): a target folder of its own, so neither build clears the other's
$env:CARGO_TARGET_DIR = Join-Path $env:LOCALAPPDATA 'Ripieno\native-target-3d'
if ($flags3d) { $env:RUSTFLAGS = $flags3d }
& $cargo build --release --manifest-path (Join-Path $root 'native\ripieno-3d\Cargo.toml')
if ($LASTEXITCODE -ne 0) { throw 'cargo build (ripieno-3d) e'' fallito' }
$to = Join-Path $root 'src\Ripieno.Avalonia\Native'
Copy-Item (Join-Path $env:CARGO_TARGET_DIR 'release\ripieno_3d.dll') $to -Force
$dll = Get-Item (Join-Path $to 'ripieno_3d.dll')
Write-Host ("ripieno_3d.dll: {0:N0} KB in {1}" -f ($dll.Length / 1KB), $to)
