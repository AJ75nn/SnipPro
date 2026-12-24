#!/bin/bash
# Tries to get other code into SnipPro, which may see the screen, the way another program on the same Mac could.
#   mac/tests/protection.sh dist/mac-arm64/SnipPro.app
# Each way is first tried on a program without protection, so that a check can't pass because the attempt itself is broken.
set -euo pipefail
app=$1
work=$(mktemp -d)
loaded=$work/loaded
fail() { echo "FAILED: $1"; exit 1; }

cat > "$work/other.c" <<'C'
#include <stdio.h>
#include <stdlib.h>
__attribute__((constructor)) static void in(void) { FILE *f = fopen(LOADED, "a"); if (f) { fprintf(f, "in %s\n", getprogname()); fclose(f); } }
C
echo 'int main(void) { return 0; }' > "$work/plain.c"
clang -dynamiclib -arch arm64 -arch x86_64 "-DLOADED=\"$loaded\"" "$work/other.c" -o "$work/other.dylib"
clang "$work/plain.c" -o "$work/plain"
clang "$work/plain.c" -o "$work/hardened"
codesign --force --options runtime --sign - "$work/hardened"

linker=(DYLD_INSERT_LIBRARIES="$work/other.dylib")
profiler=(CORECLR_ENABLE_PROFILING=1 "CORECLR_PROFILER={846F5F1C-F9AE-4B07-969E-05C26BC060D8}" CORECLR_PROFILER_PATH="$work/other.dylib")

# Whether the library was loaded since the last time.
got_in() { if [ -e "$loaded" ]; then cat "$loaded"; rm "$loaded"; else return 1; fi; }

# Runs SnipPro with some variables for a few seconds.
try() {
  # .NET would refuse to start with files that are not there, if it was told about them.
  env "$@" "$app/Contents/MacOS/SnipPro" --depsfile /tmp/nothing.json --runtimeconfig /tmp/nothing.json --additionalprobingpath /tmp/nothing &
  local process=$!
  sleep 6
  kill -0 $process || fail "SnipPro does not run with $*"
  ports=$(find "${TMPDIR:-/tmp}" -maxdepth 1 -name "dotnet-diagnostic-$process-*")
  kill $process
  wait $process || true
}

codesign -dv "$app" 2>&1 | grep 'flags=.*runtime' || fail "no hardened runtime"
if codesign -d --entitlements - "$app" 2>/dev/null | grep allow-dyld; then fail "libraries may be put in"; fi

# .NET would refuse to start if it looked for a hook that is not there.
env "${profiler[@]}" dotnet --version
got_in || fail "the control for the profiler"
[ -n "$(find "${TMPDIR:-/tmp}" -maxdepth 1 -name 'dotnet-diagnostic-*')" ] || fail "the control for the port: the build should have left programs of .NET running"
try DOTNET_STARTUP_HOOKS=/tmp/nothing.dll DOTNET_EnableDiagnostics=1 "${profiler[@]}"
if got_in; then fail "a profiler was loaded"; fi
[ -z "$ports" ] || fail "the port for debuggers is open: $ports"
echo "ok: no hook, no profiler, no port"

env "${linker[@]}" "$work/plain"
got_in || fail "the control for the linker"
env "${linker[@]}" "$work/hardened"
if got_in; then
  echo "NOTE: this Mac does not enforce the hardened runtime, so libraries put in by the linker can't be tried here. $(csrutil status)"
else
  try "${linker[@]}"
  if got_in; then fail "a library was put in"; fi
  echo "ok: no library put in"
fi
