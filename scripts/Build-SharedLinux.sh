#!/usr/bin/env bash
# Build reusable components only. Does not configure radios or start AirDrop.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
arch=${1:-native}
output=${2:-"$root/build/linux-$arch"}
case "$arch" in
  native) toolchain=() ;;
  aarch64|loongarch64) toolchain=("-DCMAKE_TOOLCHAIN_FILE=$root/platform/linux/$arch.cmake") ;;
  *) echo 'Usage: Build-SharedLinux.sh [native|aarch64|loongarch64] [output-directory]' >&2; exit 2 ;;
esac
tests=ON
if [[ "$arch" == loongarch64 ]]; then
  if [[ -n "${EZDROP_EMULATOR:-}" ]]; then
    toolchain+=("-DCMAKE_CROSSCOMPILING_EMULATOR=$EZDROP_EMULATOR")
  else
    tests=OFF
    echo 'LoongArch cross-build without emulator: build libraries only; run tests natively on the target.'
  fi
fi
for source in owl-patched owly-ca3de11584370325647b63f8d2ecf571bb10e9d2 googletest-1.15.2; do
  test -d "$root/deps/$source" || { echo "Missing prepared source: $source" >&2; exit 2; }
done
cmake -S "$root/src" -B "$output/core" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING="$tests" "${toolchain[@]}" \
  -DFETCHCONTENT_SOURCE_DIR_OWL="$root/deps/owl-patched" \
  -DFETCHCONTENT_SOURCE_DIR_OMDROP_OWL="$root/deps/owly-ca3de11584370325647b63f8d2ecf571bb10e9d2" \
  -DFETCHCONTENT_SOURCE_DIR_GOOGLETEST="$root/deps/googletest-1.15.2"
cmake --build "$output/core" --parallel "${EZDROP_JOBS:-2}"
if [[ "$tests" == ON ]]; then ctest --test-dir "$output/core" --output-on-failure; fi
if [[ "$arch" == native ]]; then
  cmake -S "$root/radio" -B "$output/radio" -G Ninja -DCMAKE_BUILD_TYPE=Release
  cmake --build "$output/radio" --parallel "${EZDROP_JOBS:-2}"
  ctest --test-dir "$output/radio" --output-on-failure
else
  echo 'Cross-build covers the protocol core. Radio needs target libusb and a separate build.'
fi
echo 'Shared-component build finished; see test output above for validation coverage.'
echo 'Full Linux AirDrop and desktop UI are not implemented yet.'
