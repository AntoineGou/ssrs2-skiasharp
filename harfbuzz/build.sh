#!/usr/bin/env bash
# HarfBuzz's shaper and subsetter in one library, named and exported as the HarfBuzzSharp native assets' library, from
# HarfBuzz's own source release and amalgamations, with this folder's patches. No optional dependency (no FreeType, GLib,
# Graphite, ICU, CoreText or DirectWrite integration). Linux and macOS (Windows: build.ps1).
#
#   ./build.sh <source folder | harfbuzz-<version>.tar.xz> <rid> <out folder>
#
# The source folder: the release's harfbuzz-<version> folder, at least its src/ and COPYING (the workflow extracts them);
# a tarball is extracted here (those two members), for local use.
# rid: osx (universal arm64 + x86_64), linux-x64, linux-arm64, linux-arm (cross-compiled with CXX=arm-linux-gnueabihf-g++),
# linux-musl-x64, linux-musl-arm64. Writes <out folder>/libHarfBuzzSharp.<dylib|so> and HarfBuzz's licence (COPYING).
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
given=${1:?usage: build.sh <source folder | tarball> <rid> <out folder>}; rid=${2:?rid}; out=${3:?out folder}
mkdir -p "$out"; out=$(cd "$out" && pwd)
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
src="$work/harfbuzz"
if [ -d "$given" ]; then
  mkdir -p "$src"; cp -R "$given/src" "$given/COPYING" "$src/"
else
  # (only what the build takes: the sources and the licence, not the test data)
  top=$(basename "$given" .tar.xz)
  tar -xJf "$given" -C "$work" "$top/src" "$top/COPYING"
  mv "$work/$top" "$src"
fi
echo "sources: $(find "$src" -type f | wc -l | tr -d ' ') files"
for p in "$here"/*.patch; do (cd "$src" && patch -p1 < "$p"); done
# (the subsetter's sources harfbuzz-subset.cc names and harfbuzz.cc does not: both amalgamations hold the core)
grep -o '"[^"]*\.cc"' "$src/src/harfbuzz.cc" | sort -u > "$work/core.txt"
grep -o '"[^"]*\.cc"' "$src/src/harfbuzz-subset.cc" | sort -u > "$work/subset.txt"
{ comm -13 "$work/core.txt" "$work/subset.txt" | tr -d '"' | sed 's/^/#include "/; s/$/"/'; } > "$work/subset-only.cc"
flags=(-O2 -std=c++17 -fPIC -DNDEBUG -DHAVE_PTHREAD -fno-exceptions -fno-rtti -fvisibility-inlines-hidden -I"$src/src")
case "$rid" in
  osx)
    clang++ "${flags[@]}" -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 -dynamiclib -install_name @rpath/libHarfBuzzSharp.dylib \
      "$src/src/harfbuzz.cc" "$work/subset-only.cc" -o "$out/libHarfBuzzSharp.dylib"
    ;;
  linux-*)
    ${CXX:-g++} "${flags[@]}" -shared -Wl,-soname,libHarfBuzzSharp.so -Wl,--as-needed -static-libstdc++ -static-libgcc \
      "$src/src/harfbuzz.cc" "$work/subset-only.cc" -o "$out/libHarfBuzzSharp.so" -lpthread -lm
    ${STRIP:-strip} --strip-unneeded "$out/libHarfBuzzSharp.so"
    ;;
  *) echo "unknown rid $rid" >&2; exit 1 ;;
esac
cp "$src/COPYING" "$out/HarfBuzz-COPYING.txt"
ls -la "$out"
