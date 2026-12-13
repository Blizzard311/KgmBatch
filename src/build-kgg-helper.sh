#!/bin/sh
set -eu

# Supply a checkout of kgg-dec and an LLVM-MinGW i686 compiler targeting msvcrt.
upstream=${1:?usage: sh src/build-kgg-helper.sh KGG_DEC_CHECKOUT I686_LLVM_MINGW_CXX}
compiler=${2:?supply the path to i686-w64-mingw32-clang++}
source_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

git -C "$upstream" archive --output="$work/source.tar" 04c6d1f27f4b307060a0a7a06a5d6c37d6992962 src LICENSE CMakeLists.txt
tar -xf "$work/source.tar" -C "$work"
cmp "$work/LICENSE" "$source_dir/KGGDEC_LICENSE"
version=$(sed -n 's/^project(kgg-dec VERSION \([0-9.]*\) LANGUAGES CXX)$/\1/p' "$work/CMakeLists.txt")
test "$version" = "0.5.1"
patch -d "$work" -p1 < "$source_dir/KggHelper.patch"

"$compiler" -std=c++20 -O2 -static -s -DNOMINMAX -DNDEBUG -DKGGDEC_PROJECT_VERSION=\"$version\" \
  -ffunction-sections -fdata-sections -Wl,--gc-sections,--no-insert-timestamp \
  -I "$work/src/common" -I "$work/src/tc_tea" \
  "$work/src/main.cpp" "$work/src/utils/cli.cpp" "$work/src/common/base64.cpp" "$work/src/infra/infra.cpp" \
  "$work/src/qmc2/ekey.cpp" "$work/src/qmc2/qmc2_factory.cpp" \
  "$work/src/qmc2/qmc2_map.cpp" "$work/src/qmc2/qmc2_rc4.cpp" \
  "$work/src/tc_tea/tc_tea.cpp" -lshell32 -lole32 -luuid -o "$work/kgg-dec.exe"
cp "$work/kgg-dec.exe" "$source_dir/KGGDEC"
