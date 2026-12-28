#!/bin/zsh
set -eu
HERE="${0:A:h}"
cd "$HERE/../.."
VERSION=$(awk '/^m_EditorVersion:/ { print $2 }' TestProject~/ProjectSettings/ProjectVersion.txt)
MONO="${UNITY_MONO:-/Applications/Unity/Hub/Editor/$VERSION/Unity.app/Contents/Resources/Scripting/MonoBleedingEdge}"
export MONO_PATH="$MONO/lib/mono/4.5"
OUT=$(mktemp -d)
trap 'rm -f "$OUT/queue.exe"; rmdir "$OUT"' EXIT
"$MONO/bin/mono" "$MONO_PATH/csc.exe" -nologo -langversion:latest -out:"$OUT/queue.exe" \
  Runtime/Bearound*.cs Runtime/Internal/*.cs "$HERE/QueueProbe.cs"
"$MONO/bin/mono" "$OUT/queue.exe"
