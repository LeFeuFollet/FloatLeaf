#!/bin/bash
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
image="${1:?Pass the path to the packaged DMG}"
work="$(mktemp -d)"
mount="$work/volume"
mkdir "$mount"
pid=""
cleanup() {
    if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi
    hdiutil detach "$mount" -quiet || true
    rm -rf "$work"
}
trap cleanup EXIT
hdiutil attach -quiet -readonly -nobrowse -mountpoint "$mount" "$image"
app="$mount/FloatLeaf.app"
bin="$app/Contents/MacOS"
resources="$app/Contents/Resources"
codesign --verify --strict --deep "$app"
xcrun clang -std=c11 -Wall -Wextra -Werror "$root/macOS/Tests/Native/HoldKeysSmoke.c" -o "$work/hold-keys-smoke"
"$work/hold-keys-smoke" || { echo "HoldKeysSmoke.c failed on line $?" >&2; exit 1; }
xcrun clang -fobjc-arc "$root/macOS/Tests/Native/ReaderSmoke.m" -framework Cocoa -framework WebKit \
    -L"$bin" -lFloatLeafReader -Wl,-rpath,"$bin" -o "$work/reader-smoke"
reader_status=0
"$work/reader-smoke" "$resources" || reader_status=$?

book="$work/package-test.epub"
dotnet run --no-build -c Release --project "$root/macOS/Tests/Core/CoreSmoke.csproj" -- --write-epub "$book"
mkdir -p "$work/home/Library/Application Support"
HOME="$work/home" CFFIXED_USER_HOME="$work/home" "$bin/FloatLeaf" "$book" > "$work/app.log" 2>&1 &
pid=$!
catalog="$work/home/Library/Application Support/FloatLeaf/library.json"
for ((i=0; i<120; i++)); do
    if ! kill -0 "$pid" 2>/dev/null; then cat "$work/app.log" >&2; exit 1; fi
    if [[ -f "$catalog" ]] && /usr/bin/grep -q '"LastBookId":"[A-F0-9]' "$catalog"; then
        sleep 2
        if ! kill -0 "$pid" 2>/dev/null; then cat "$work/app.log" >&2; exit 1; fi
        echo "Packaged app opened the supplied EPUB from a read-only disk image."
        exit "$reader_status"
    fi
    sleep 0.5
done
cat "$work/app.log" >&2
echo "App did not record the opened EPUB in the isolated library at $catalog" >&2
exit 1
