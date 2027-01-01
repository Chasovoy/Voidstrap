#!/usr/bin/env bash
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
RID="$1"
OUTPUT="$2"
TARGET_DIR="$3"
if [ -z "$RID" ] || [ -z "$OUTPUT" ]; then
  echo "voidcontrol: runtime identifier and output path are required" >&2
  exit 2
fi
if [ -z "$TARGET_DIR" ]; then TARGET_DIR="$ROOT/native/voidcontrol/target"; fi
NATIVE_TARGET_ROOT="$(printenv VOIDSTRAP_NATIVE_TARGET_ROOT 2>/dev/null || true)"
if [ -n "$NATIVE_TARGET_ROOT" ]; then TARGET_DIR="$NATIVE_TARGET_ROOT/voidcontrol"; fi
GLIBC_FLOOR="$(printenv VOIDSTRAP_VOIDCONTROL_GLIBC 2>/dev/null || true)"
if [ -z "$GLIBC_FLOOR" ]; then GLIBC_FLOOR=2.17; fi

case "$RID" in
  linux-x64) TRIPLE=x86_64-unknown-linux-gnu; FILE=libvoidcontrol.so ;;
  linux-arm64) TRIPLE=aarch64-unknown-linux-gnu; FILE=libvoidcontrol.so ;;
  linux-musl-x64) TRIPLE=x86_64-unknown-linux-musl; FILE=libvoidcontrol.so ;;
  linux-musl-arm64) TRIPLE=aarch64-unknown-linux-musl; FILE=libvoidcontrol.so ;;
  osx-x64) TRIPLE=x86_64-apple-darwin; FILE=libvoidcontrol.dylib ;;
  osx-arm64) TRIPLE=aarch64-apple-darwin; FILE=libvoidcontrol.dylib ;;
  *) echo "voidcontrol: no native build for $RID; the managed preset catalog remains available"; exit 0 ;;
esac

case "$TRIPLE" in
  *-apple-darwin)
    [ "$(uname -s)" = "Darwin" ] || { echo "voidcontrol: $RID is only built on macOS"; exit 0; }
    ;;
  *-linux-*)
    [ "$(uname -s)" = "Linux" ] || { echo "voidcontrol: $RID is only built on Linux"; exit 0; }
    ;;
esac

PATH="$PATH:$HOME/.cargo/bin"
command -v cargo >/dev/null 2>&1 || { echo "voidcontrol: cargo is not installed; using the managed preset catalog"; exit 0; }

if command -v rustup >/dev/null 2>&1; then
  rustup target list --installed 2>/dev/null | grep -qx "$TRIPLE" || rustup target add "$TRIPLE" >/dev/null 2>&1 || true
fi

case "$TRIPLE" in
  *-linux-musl)
    RUSTFLAGS="$(printenv RUSTFLAGS 2>/dev/null || true) -C target-feature=-crt-static"
    export RUSTFLAGS
    ;;
esac

BUILD_TARGET="$TRIPLE"
CACHE_HOME="$(printenv XDG_CACHE_HOME 2>/dev/null || true)"
if [ -z "$CACHE_HOME" ]; then CACHE_HOME="$HOME/.cache"; fi
ZIGBUILD_HOME="$CACHE_HOME/voidstrap/zigbuild"
[ -x "$ZIGBUILD_HOME/bin/cargo-zigbuild" ] && PATH="$ZIGBUILD_HOME/bin:$PATH"

USE_ZIGBUILD=0
if [ "$(uname -s)" = "Linux" ] && command -v cargo-zigbuild >/dev/null 2>&1 && { command -v zig >/dev/null 2>&1 || "$(dirname "$(command -v cargo-zigbuild)")/python" -c "import ziglang" >/dev/null 2>&1 || python3 -c "import ziglang" >/dev/null 2>&1; }; then
  USE_ZIGBUILD=1
  case "$TRIPLE" in
    *-linux-gnu) BUILD_TARGET="$TRIPLE.$GLIBC_FLOOR" ;;
  esac
fi

if [ "$USE_ZIGBUILD" -eq 0 ]; then
  case "$TRIPLE" in
    aarch64-unknown-linux-gnu)
      if [ "$(uname -m)" != "aarch64" ]; then
        command -v aarch64-linux-gnu-gcc >/dev/null 2>&1 || { echo "voidcontrol: no aarch64 linker is installed"; exit 0; }
        export CARGO_TARGET_AARCH64_UNKNOWN_LINUX_GNU_LINKER=aarch64-linux-gnu-gcc
      fi
      ;;
    *-linux-musl)
      echo "voidcontrol: musl builds need cargo-zigbuild"
      exit 0
      ;;
  esac
fi

if [ "$USE_ZIGBUILD" -eq 1 ]; then
  cargo zigbuild --release --locked --quiet --target "$BUILD_TARGET" --manifest-path "$ROOT/native/voidcontrol/Cargo.toml" --target-dir "$TARGET_DIR"
else
  cargo build --release --locked --quiet --target "$BUILD_TARGET" --manifest-path "$ROOT/native/voidcontrol/Cargo.toml" --target-dir "$TARGET_DIR"
fi
BUILD_STATUS=$?
if [ "$BUILD_STATUS" -ne 0 ]; then
  echo "voidcontrol: native build failed for $RID; using the managed preset catalog"
  rm -f "$OUTPUT"
  exit 0
fi

mkdir -p "$(dirname "$OUTPUT")" || {
  echo "voidcontrol: could not create the output directory; using the managed preset catalog"
  rm -f "$OUTPUT"
  exit 0
}
if ! cp "$TARGET_DIR/$TRIPLE/release/$FILE" "$OUTPUT"; then
  echo "voidcontrol: could not copy the native library; using the managed preset catalog"
  rm -f "$OUTPUT"
  exit 0
fi
if ! chmod 644 "$OUTPUT"; then
  echo "voidcontrol: could not set native library permissions; using the managed preset catalog"
  rm -f "$OUTPUT"
  exit 0
fi
echo "voidcontrol: built $FILE for $RID"
