#!/bin/sh
# Builds the audio engine (native/ripieno-audio) for Android phones, from Windows (Git Bash) or Linux:
#   32 bit (armeabi-v7a, e.g. Galaxy A13) and 64 bit (arm64-v8a) -> src/Ripieno.Android/Native/<abi>/libripieno_audio.so
# Needs, all in $RIPIENO_ANDROID (default %LocalAppData%\Android):
#   ndk/android-ndk-*            the Android NDK (its linker and system libraries)
#   rust-android/lib/rustlib/*   rust-std of the two targets, the same version as cargo (static.rust-lang.org);
#                                the crate has no dependencies nor build script, so nothing of the PC is needed there
# RIPIENO_CARGO = the path of cargo when it is not in the PATH.
set -e
root=$(cd "$(dirname "$0")/.." && pwd)
android="${RIPIENO_ANDROID:-$LOCALAPPDATA/Android}"
android=$(cd "$android" && pwd)
cargo="${RIPIENO_CARGO:-$(command -v cargo || true)}"
for d in c d e f; do [ -n "$cargo" ] || cargo=$(ls -d /$d/MyData/*/Programmazione/rust/*/bin/cargo.exe 2>/dev/null | tail -1); done
[ -n "$cargo" ] || { echo "cargo not found: set RIPIENO_CARGO" >&2; exit 1; }
PATH="$(dirname "$cargo"):$PATH"; export PATH
bin=$(ls -d "$android"/ndk/android-ndk-*/toolchains/llvm/prebuilt/*/bin | tail -1)
native() { if command -v cygpath >/dev/null; then cygpath -m "$1"; else echo "$1"; fi; }
[ -f "$bin/clang.exe" ] && ext=.cmd || ext=
export CARGO_TARGET_DIR="$(native "$android")/target"
export CARGO_TARGET_ARMV7_LINUX_ANDROIDEABI_LINKER="$(native "$bin")/armv7a-linux-androideabi26-clang$ext"
export CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER="$(native "$bin")/aarch64-linux-android26-clang$ext"
# 16 KB pages: asked by Android 15 and later, good for the older ones too
# In a file: Git Bash rewrites paths inside environment variables
cat > "$android/cargo-android.toml" <<TOML
[build]
rustflags = ["--sysroot", "$(native "$android/rust-android")", "-Clink-arg=-Wl,-z,max-page-size=16384"]

[target.armv7-linux-androideabi]
rustflags = ["--sysroot", "$(native "$android/rust-android")", "-Clink-arg=-Wl,-z,max-page-size=16384", "-Ctarget-feature=+neon"]
TOML
# 32 bit: every phone with Android 8 has NEON; its intrinsics are not yet marked stable in Rust for this processor (only
# this crate, only this target: see the feature line of lib.rs)
export RUSTC_BOOTSTRAP=ripieno_audio

for pair in armv7-linux-androideabi:armeabi-v7a aarch64-linux-android:arm64-v8a; do
  target=${pair%%:*}; abi=${pair##*:}
  "$cargo" build --config "$(native "$android/cargo-android.toml")" --release --target "$target" --manifest-path "$(native "$root/native/ripieno-audio/Cargo.toml")"
  mkdir -p "$root/src/Ripieno.Android/Native/$abi"
  cp "$android/target/$target/release/libripieno_audio.so" "$root/src/Ripieno.Android/Native/$abi/"
  echo "$abi: $(wc -c < "$root/src/Ripieno.Android/Native/$abi/libripieno_audio.so") bytes"
done
