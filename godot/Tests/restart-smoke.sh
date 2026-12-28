#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
fixture=$(mktemp -d "${TMPDIR:-/tmp}/focuspet-restart-XXXXXXXX")
trap 'rm -rf -- "$fixture"' EXIT HUP INT TERM
dotnet build "$here/FocusPet.Tests.csproj" --nologo
for step in start pause resume finish claim duplicate; do
  dotnet run --no-build --project "$here/FocusPet.Tests.csproj" -- --restart-fixture "$step" "$fixture"
done
