#!/bin/sh
# Build a dependency-free Android AAR using official JDK 17 and SDK android-36.
# No native business logic or third-party library. Generated AAR is not checked in.
set -eu
: "${JAVA_HOME:?Set JAVA_HOME to JDK 17}"
: "${ANDROID_SDK_ROOT:?Set ANDROID_SDK_ROOT to the Android SDK}"
base=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
out="$base/../FocusPet/addons/focuspet-notifications.aar"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
mkdir -p "$work/classes" "$work/test" "$work/aar"
"$JAVA_HOME/bin/javac" --release 8 -d "$work/test" \
    "$base/src/com/focuspet/notifications/AlarmToken.java" \
    "$base/tests/com/focuspet/notifications/AlarmTokenTest.java"
"$JAVA_HOME/bin/java" -cp "$work/test" com.focuspet.notifications.AlarmTokenTest
"$JAVA_HOME/bin/javac" --release 8 -classpath "$ANDROID_SDK_ROOT/platforms/android-36/android.jar" \
    -d "$work/classes" "$base"/src/com/focuspet/notifications/*.java
"$JAVA_HOME/bin/jar" --create --file "$work/aar/classes.jar" -C "$work/classes" .
cp "$base/AndroidManifest.xml" "$work/aar/AndroidManifest.xml"
: > "$work/aar/R.txt"
mkdir -p "$(dirname "$out")"
# AAR is a ZIP containing a library manifest and compiled classes.
"$JAVA_HOME/bin/jar" --create --file "$out" -C "$work/aar" .
echo "Built $out"
