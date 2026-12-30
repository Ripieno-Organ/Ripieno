#!/bin/bash
# Ripieno for Linux in one file: publish/Ripieno-<version>-x86_64.AppImage (27 Dec 2026). The one owner of the Linux
# package, run by hand and by GitHub (.github/workflows/release.yml and build.yml).
#   tools/build-native.sh first, then   tools/publish-linux.sh
# Inside: the program with its .NET, PortAudio and RtMidi (the user installs nothing), the canti, the themes.
# The package runs on systems as old as the one it is made on (glibc): the public one is made on Ubuntu 22.04.
# Needs: .NET SDK 10, python3 with Pillow (the icon), libportaudio2 and librtmidi6 or 7 installed, internet the first time.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
work="$root/publish/linux"
app="$work/Ripieno.AppDir"
bin="$app/usr/bin"
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/src/Ripieno.Avalonia/Ripieno.Avalonia.csproj" | head -1)

for lib in src/Ripieno.Player.Engine/Native/libripieno_audio.so src/Ripieno.Avalonia/Native/libripieno_3d.so; do
  [ -f "$root/$lib" ] || { echo "$lib is missing: run tools/build-native.sh" >&2; exit 1; }
done

rm -rf "$work"
mkdir -p "$bin" "$app/usr/lib-spare" "$app/usr/share/icons/hicolor/256x256/apps"
dotnet publish "$root/src/Ripieno.Avalonia" -c Release -r linux-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$bin"
rm -f "$bin"/*.pdb "$bin"/*.dll.lib

# The system's sound and MIDI libraries: beside the program under the name .NET looks for first (NativeLibraryNames.cs)
found() { ldconfig -p | awk -v n="$1" '$1==n && /x86-64/ {print $NF; exit}'; }
take() { # take <file name wanted> <library name>...
  local as=$1 path; shift
  for name in "$@"; do path=$(found "$name"); if [ -n "$path" ]; then cp -L "$path" "$bin/$as"; echo "$name -> $as"; return; fi; done
  echo "none of: $*. Install libportaudio2 and librtmidi6 (or librtmidi7)" >&2; exit 1
}
take libportaudio.so libportaudio.so.2
take librtmidi.so librtmidi.so.7 librtmidi.so.6
# What those two ask for, for the systems that have not got it (never before the system's own: JACK's client library must
# be the one of its server). ALSA and the C/C++ libraries are always the system's
for lib in $(ldd "$bin/libportaudio.so" "$bin/librtmidi.so" | awk '$3 ~ /^\// {print $3}' | sort -u); do
  case "$(basename "$lib")" in
    libasound.so.*|libc.so.*|libm.so.*|libmvec.so.*|libgcc_s.so.*|libstdc++.so.*|libpthread.so.*|libdl.so.*|librt.so.*|libresolv.so.*) ;;
    *) cp -L "$lib" "$app/usr/lib-spare/" ;;
  esac
done

cat > "$app/AppRun" <<'RUN'
#!/bin/sh
# The spare libraries come last: the system's own, where there are, win
here=$(dirname "$(readlink -f "$0")")
if ! /sbin/ldconfig -p 2>/dev/null | grep -q 'libjack\.so\.0 '; then
  export LD_LIBRARY_PATH="${LD_LIBRARY_PATH:+$LD_LIBRARY_PATH:}$here/usr/lib-spare"
fi
exec "$here/usr/bin/Ripieno" "$@"
RUN
chmod +x "$app/AppRun" "$bin/Ripieno"

cat > "$app/ripieno.desktop" <<'DESK'
[Desktop Entry]
Type=Application
Name=Ripieno
Comment=Virtual pipe organ and music for the liturgy
Comment[it]=Organo a canne virtuale e canti per la liturgia
Exec=Ripieno
Icon=ripieno
Categories=AudioVideo;Audio;Music;
StartupWMClass=Ripieno
Terminal=false
DESK
python3 - "$root/src/Ripieno.Avalonia/Ripieno.ico" "$app/ripieno.png" <<'PY'
import sys
from PIL import Image
icon = Image.open(sys.argv[1]); icon.size = (256, 256); icon.convert('RGBA').save(sys.argv[2])
PY
cp "$app/ripieno.png" "$app/usr/share/icons/hicolor/256x256/apps/ripieno.png"
ln -sf ripieno.png "$app/.DirIcon"

# Nothing left behind: what publish-app.ps1 checks for Windows
missing=""
for file in Ripieno libripieno_audio.so libripieno_3d.so libportaudio.so librtmidi.so Resources/HwObjectsAttributesDict.txt Themes/LEGGIMI.txt; do
  [ -e "$bin/$file" ] || missing="$missing $file"
done
same() { [ "$(find "$bin/$1" -type f | wc -l)" -ge "$2" ] || missing="$missing $1"; }
same Canti "$(find "$root/Canti" -maxdepth 1 -type f \( -name '*.cantoRipieno' -o -name '*.pdf' -o -name '*.txt' \) | wc -l)"
same ImpulseResponses "$(find "$root/assets/ImpulseResponses" -type f | wc -l)"
[ "$(find "$bin/OCR" -name '*.onnx' | wc -l)" -ge 2 ] || missing="$missing OCR"
[ -z "$missing" ] || { echo "Incomplete publish, missing:$missing" >&2; exit 1; }
"$app/AppRun" --prova-avvio
"$app/AppRun" --prova-ocr || { echo "the reading of words (PaddleOCR) does not start" >&2; exit 1; }

# The tool that packs, one version with its fingerprint, kept for the next time
tools="${XDG_CACHE_HOME:-$HOME/.cache}/ripieno-build"
mkdir -p "$tools"
get() { # get <file> <address> <sha256>
  echo "$3  $tools/$1" | sha256sum -c --status 2>/dev/null || curl -fsSL -o "$tools/$1" "$2"
  echo "$3  $tools/$1" | sha256sum -c --status || { echo "$1: not the file expected" >&2; exit 1; }
}
get appimagetool https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0
get runtime-x86_64 https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64 2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d
chmod +x "$tools/appimagetool"
out="$root/publish/Ripieno-$version-x86_64.AppImage"
rm -f "$out"
ARCH=x86_64 "$tools/appimagetool" --appimage-extract-and-run --no-appstream --runtime-file "$tools/runtime-x86_64" "$app" "$out"
chmod +x "$out"
echo "Ripieno $version for Linux: $out ($(du -h "$out" | cut -f1)), needs glibc $(find "$bin" -maxdepth 1 -name '*.so' -exec objdump -T {} + 2>/dev/null | grep -oE 'GLIBC_[0-9.]+' | sort -V | tail -1 | cut -d_ -f2) or newer"
