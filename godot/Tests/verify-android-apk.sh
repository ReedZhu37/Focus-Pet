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
printf '%s\n' "$symbols" | grep -Fx FocusReminderPlan
unzip -p "$apk" assets/.godot/mono/publish/arm64/FocusPet.dll | strings | grep -Fx AndroidReminders
if [ "$configuration" = debug ]; then
    printf '%s\n' "$symbols" | grep -Fx AddDebugResources
elif printf '%s\n' "$symbols" | grep -Fx AddDebugResources; then
    echo "Release APK contains debug reward API" >&2
    exit 1
fi
# Stage 8: receiver and both permissions must be present in the merged manifest.
printf '%s\n' "$manifest" | grep -F 'android.permission.POST_NOTIFICATIONS'
printf '%s\n' "$manifest" | grep -F 'android.permission.SCHEDULE_EXACT_ALARM'
receiver=$(printf '%s\n' "$manifest" | grep -A 3 -F 'android:name(0x01010003)="com.focuspet.notifications.FocusCompletionReceiver"')
printf '%s\n' "$receiver" | grep -F 'android:exported(0x01010010)=(type 0x12)0x0'
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
for dex in $(printf '%s\n' "$entries" | grep -E '^classes([0-9]+)?\.dex$'); do
    unzip -p "$apk" "$dex" > "$work/$dex"
    "$tools/dexdump" "$work/$dex" > "$work/$dex.txt"
done
grep -F "Lcom/focuspet/notifications/FocusCompletionReceiver;" "$work/"*.txt | grep -F "Class descriptor"
grep -F "Lcom/focuspet/notifications/FocusNotificationBridge;" "$work/"*.txt | grep -F "Class descriptor"
echo "PASS: $configuration Android APK structure, signature and notification receiver"
