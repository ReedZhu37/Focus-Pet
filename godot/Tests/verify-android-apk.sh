#!/bin/sh
# Verify package integrity and inclusion of .NET assemblies/runtime; does not test execution.
set -eu
if [ "$#" -ne 3 ]; then
    echo "Usage: $0 <Android SDK build-tools directory> <apk> <debug|release>" >&2
    exit 2
fi
tools=$1
apk=$2
configuration=$3
case "$configuration" in debug|release) ;; *) exit 2;; esac
"$tools/apksigner" verify "$apk"
unzip -tq "$apk"
badging=$("$tools/aapt" dump badging "$apk")
printf '%s\n' "$badging" | grep -F "package: name='com.focuspet.godot.qa'"
printf '%s\n' "$badging" | grep -Fx "application-label:'FocusPet Godot QA'"
printf '%s\n' "$badging" | grep -Fx "sdkVersion:'24'"
printf '%s\n' "$badging" | grep -Fx "targetSdkVersion:'36'"
printf '%s\n' "$badging" | grep -Fx "native-code: 'arm64-v8a'"
manifest=$("$tools/aapt" dump xmltree "$apk" AndroidManifest.xml)
printf '%s\n' "$manifest" | grep -F 'com.godot.game.GodotAppLauncher'
printf '%s\n' "$manifest" | grep -F 'android.intent.category.LAUNCHER'
entries=$(unzip -Z1 "$apk")
for entry in \
    lib/arm64-v8a/libgodot_android.so \
    lib/arm64-v8a/libmonosgen-2.0.so \
    assets/.godot/mono/publish/arm64/FocusPet.dll \
    assets/.godot/mono/publish/arm64/FocusPet.Core.dll \
    assets/.godot/mono/publish/arm64/FocusPet.runtimeconfig.json; do
    printf '%s\n' "$entries" | grep -Fx "$entry"
done
if [ "$configuration" = debug ]; then
    printf '%s\n' "$badging" | grep -Fx application-debuggable
else
    if printf '%s\n' "$badging" | grep -Fx application-debuggable; then
        echo "Release APK must not be debuggable" >&2
        exit 1
    fi
fi
# CLI binary-string metadata check: debug resource method must be present in debug, absent in release.
symbols=$(unzip -p "$apk" assets/.godot/mono/publish/arm64/FocusPet.Core.dll | strings)
if [ "$configuration" = debug ]; then
    printf '%s\n' "$symbols" | grep -Fx AddDebugResources
elif printf '%s\n' "$symbols" | grep -Fx AddDebugResources; then
    echo "Release APK contains debug reward API" >&2
    exit 1
fi
echo "PASS: $configuration Android APK structure and signature"
