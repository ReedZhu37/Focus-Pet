#!/bin/sh
# Reproducible Android QA export; Godot SDK/keystore configured in the editor.
set -eu
if [ "$#" -ne 2 ]; then echo "Usage: $0 <debug|release> <output APK>" >&2; exit 2; fi
config=$1
case "$config" in debug|release) ;; *) exit 2;; esac
case "$2" in /*) apk=$2;; *) apk="$PWD/$2";; esac
case "$apk" in *.apk) ;; *) echo "Output must be an APK file" >&2; exit 2;; esac
: "${GODOT:=godot}"
: "${ANDROID_SDK_ROOT:?Set ANDROID_SDK_ROOT}"
base=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
project="$base/../FocusPet"
mkdir -p "$(dirname "$apk")"
sh "$base/build.sh"
"$GODOT" --headless --path "$project" --editor --import --quit
if [ -f "$project/android/.build_version" ]; then
    "$GODOT" --headless --path "$project" "--export-$config" Android "$apk" >"$apk.export.log" 2>&1 || { cat "$apk.export.log"; exit 1; }
else
    "$GODOT" --headless --path "$project" --install-android-build-template "--export-$config" Android "$apk" >"$apk.export.log" 2>&1 || { cat "$apk.export.log"; exit 1; }
fi
# Godot can emit a structurally valid APK even when .NET publication fails.
if grep -E 'ERROR: (Export \.NET Project|Export:|Project export)' "$apk.export.log"; then exit 1; fi
sh "$base/../Tests/verify-android-apk.sh" "$ANDROID_SDK_ROOT/build-tools/36.1.0" "$apk" "$config"
