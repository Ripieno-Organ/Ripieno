#!/bin/bash
# The kit of the night tests for a Linux PC where nothing is installed: publish/ripieno-prove-notte-<version>.zip with the
# AppImage, RipienoCheck (.NET inside), prove-notte.sh and the pieces. Runs on Windows (Git Bash) too.
#   tools/kit-prove-linux.sh <Ripieno-….AppImage> <libripieno_audio.so of the same build>
set -euo pipefail
appimage=$(realpath "$1"); engine=$(realpath "$2")
root=$(cd "$(dirname "$0")/.." && pwd); cd "$root"
PY=$(command -v python3 || command -v python)
version=$(basename "$appimage" | sed 's/^Ripieno-\(.*\)-x86_64.AppImage$/\1/')
kit="publish/prove-notte"; rm -rf "$kit"; mkdir -p "$kit"
dotnet publish tools/OrganCheck -c Release -r linux-x64 --self-contained true -p:DebugType=None -v q -nologo -o "$kit/RipienoCheck"
cp "$engine" "$kit/RipienoCheck/libripieno_audio.so"
rm -f "$kit"/RipienoCheck/*.dll.lib "$kit/RipienoCheck/ripieno_audio.dll"
cp "$appimage" tools/prove-notte.sh tools/prove-notte-rapporto.py "$kit/"
cp Canti/*Passacaglia*BWV\ 582.cantoRipieno "$kit/passacaglia.cantoRipieno"
"$PY" tools/gradini-midi.py "$kit/gradini.mid"
# Zipped with the permission to run and with Linux's line ends in the scripts, whatever system it is made on
"$PY" - "$kit" "publish/ripieno-prove-notte-$version.zip" <<'P'
import sys, zipfile
from pathlib import Path
kit, target = Path(sys.argv[1]), sys.argv[2]
with zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as z:
    for f in sorted(kit.rglob('*')):
        if f.is_dir(): continue
        data = f.read_bytes()
        if f.suffix in ('.sh', '.py'): data = data.replace(b'\r\n', b'\n')
        info = zipfile.ZipInfo('ripieno-prove-notte/' + f.relative_to(kit).as_posix(), (2026, 1, 1, 0, 0, 0))
        info.create_system = 3
        info.external_attr = (0o755 if f.suffix in ('.sh', '.AppImage') or f.name == 'RipienoCheck' else 0o644) << 16
        z.writestr(info, data, zipfile.ZIP_STORED if f.suffix == '.AppImage' else zipfile.ZIP_DEFLATED)
print(target)
P
sha256sum "publish/ripieno-prove-notte-$version.zip" "$appimage"
