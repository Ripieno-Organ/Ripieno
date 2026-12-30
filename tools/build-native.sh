#!/bin/sh
# Builds Ripieno's two native libraries for Linux or macOS (Windows: tools/build-native.ps1):
#   - the audio engine (native/ripieno-audio) -> src/Ripieno.Player.Engine/Native/libripieno_audio.so / .dylib
#   - the 3D organ renderer (native/ripieno-3d, wgpu) -> src/Ripieno.Avalonia/Native/libripieno_3d.so / .dylib
# where the .NET projects take them.
#   tools/build-native.sh
# Needs Rust (https://rustup.rs). On macOS each library is made for Apple silicon and Intel together.
set -e
root=$(cd "$(dirname "$0")/.." && pwd)

# build <crate folder> <library name> <destination folder>
build() {
  manifest="$root/native/$1/Cargo.toml"
  target="${CARGO_TARGET_DIR:-$root/native/$1/target}"
  mkdir -p "$3"
  case "$(uname -s)" in
    Darwin)
      rustup target add aarch64-apple-darwin x86_64-apple-darwin >/dev/null
      cargo build --release --manifest-path "$manifest" --target aarch64-apple-darwin
      cargo build --release --manifest-path "$manifest" --target x86_64-apple-darwin
      lipo -create -output "$3/lib$2.dylib" \
        "$target/aarch64-apple-darwin/release/lib$2.dylib" \
        "$target/x86_64-apple-darwin/release/lib$2.dylib"
      echo "lib$2.dylib in $3"
      ;;
    *)
      cargo build --release --manifest-path "$manifest"
      cp "$target/release/lib$2.so" "$3/"
      echo "lib$2.so in $3"
      ;;
  esac
}

build ripieno-audio ripieno_audio "$root/src/Ripieno.Player.Engine/Native"
build ripieno-3d ripieno_3d "$root/src/Ripieno.Avalonia/Native"
