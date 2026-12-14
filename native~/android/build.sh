#!/usr/bin/env bash
# Builds the Android bridge AAR and copies it into the Unity package.
set -euo pipefail

cd "$(dirname "$0")"

: "${JAVA_HOME:=/opt/homebrew/opt/openjdk@17/libexec/openjdk.jdk/Contents/Home}"
: "${ANDROID_HOME:=$HOME/Library/Android/sdk}"
export JAVA_HOME ANDROID_HOME

./gradlew :bridge:assembleRelease

OUT="../../Runtime/Plugins/Android/bearound-unity-bridge.aar"
mkdir -p "$(dirname "$OUT")"
cp bridge/build/outputs/aar/bridge-release.aar "$OUT"
shasum -a 256 "$OUT"
