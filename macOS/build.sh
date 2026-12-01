#!/bin/bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
arch="${1:-arm64}"
case "$arch" in
    arm64) rid=osx-arm64 ;;
    x86_64) rid=osx-x64 ;;
    *) echo "Usage: bash macOS/build.sh [arm64|x86_64]" >&2; exit 2 ;;
esac

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
app="$work/image/FloatLeaf.app"
bin="$app/Contents/MacOS"
resources="$app/Contents/Resources"
mkdir -p "$bin" "$resources/fonts" "$root/dist"

dotnet publish "$root/macOS/FloatLeaf.Mac.csproj" -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -o "$bin"
xcrun clang -arch "$arch" -mmacosx-version-min=15.0 -fobjc-arc -dynamiclib \
    "$root"/macOS/Native/*.m -framework Cocoa -framework WebKit -framework Carbon -framework ApplicationServices \
    -install_name @rpath/libFloatLeafReader.dylib -o "$bin/libFloatLeafReader.dylib"
cp "$root/macOS/Info.plist" "$app/Contents/"
cp "$root"/macOS/Resources/* "$resources/"
cp "$root"/assets/fonts/* "$resources/fonts/"
cp "$root/LICENSE" "$resources/"
plutil -lint "$app/Contents/Info.plist"

identity="${CODESIGN_IDENTITY:--}"
sign=(--force --sign "$identity")
if [[ "$identity" != "-" ]]; then sign+=(--timestamp); fi
while IFS= read -r -d '' item; do
    if file -b "$item" | grep -q 'Mach-O'; then
        codesign "${sign[@]}" "$item"
    else
        mv "$item" "$resources/"
    fi
done < <(find "$bin" -type f ! -name FloatLeaf -print0)
codesign "${sign[@]}" --options runtime --entitlements "$root/macOS/Entitlements.plist" "$app"
codesign --verify --deep --strict "$app"

ln -s /Applications "$work/image/Applications"
name="FloatLeaf-macOS-$arch.dmg"
hdiutil create -quiet -fs HFS+ -format UDZO -volname FloatLeaf -srcfolder "$work/image" "$work/$name"
if [[ "$identity" != "-" ]]; then
    codesign "${sign[@]}" "$work/$name"
fi
if [[ -n "${NOTARY_PROFILE:-}" ]]; then
    xcrun notarytool submit "$work/$name" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$work/$name"
fi
hdiutil verify "$work/$name" > /dev/null
mv -f "$work/$name" "$root/dist/$name"
echo "$root/dist/$name"
