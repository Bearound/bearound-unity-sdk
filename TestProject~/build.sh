#!/bin/zsh
# Builds the proof app. Usage: build.sh <android|ios-sim|ios-device>
set -u

DIR="${0:A:h}"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/6000.3.30f1/Unity.app/Contents/MacOS/Unity}"

case "${1:-}" in
  android)    TARGET=Android; METHOD=BearoundProof.Editor.ProofBuild.BuildAndroid ;;
  ios-sim)    TARGET=iOS;     METHOD=BearoundProof.Editor.ProofBuild.BuildIosSimulator ;;
  ios-device) TARGET=iOS;     METHOD=BearoundProof.Editor.ProofBuild.BuildIosDevice ;;
  *) echo "usage: $0 <android|ios-sim|ios-device>" >&2; exit 2 ;;
esac

NAME="$1"
mkdir -p "$DIR/Logs"
LOG="$DIR/Logs/$NAME.log"

"$UNITY" -batchmode -quit -projectPath "$DIR" -buildTarget "$TARGET" -executeMethod "$METHOD" -logFile "$LOG"
RC=$?
if [ $RC -ne 0 ]; then
  echo "Unity exited with $RC. Last lines of $LOG:" >&2
  tail -n 60 "$LOG" >&2
  exit $RC
fi

case "$NAME" in
  android)
    APK="$DIR/Builds/android/proof.apk"
    echo "== APK: $APK"
    ls -l "$APK"
    unzip -l "$APK" | grep -E 'lib/arm64-v8a/libil2cpp\.so|classes[0-9]*\.dex' || echo "no il2cpp library or dex files found"
    ;;
  ios-sim)
    PROJECT="$DIR/Builds/ios-sim/Unity-iPhone.xcodeproj"
    DERIVED="$DIR/Builds/ios-sim/DerivedData"
    # The External Dependency Manager adds a CocoaPods workspace around the generated project; build it when present.
    WORKSPACE="$DIR/Builds/ios-sim/Unity-iPhone.xcworkspace"
    if [ -d "$WORKSPACE" ]; then CONTAINER=(-workspace "$WORKSPACE"); else CONTAINER=(-project "$PROJECT"); fi
    xcodebuild "${CONTAINER[@]}" -scheme Unity-iPhone -configuration Release -sdk iphonesimulator \
      -derivedDataPath "$DERIVED" CODE_SIGNING_ALLOWED=NO build
    RC=$?
    if [ $RC -ne 0 ]; then
      echo "xcodebuild failed with $RC" >&2
      exit $RC
    fi
    APP=$(echo "$DERIVED"/Build/Products/Release-iphonesimulator/*.app(N[1]))
    echo "== App: $APP"
    echo "== Frameworks/"
    ls -1 "$APP/Frameworks"
    echo "== otool -L UnityFramework (Bearound)"
    otool -L "$APP/Frameworks/UnityFramework.framework/UnityFramework" | grep -i Bearound || echo "no Bearound entry"
    echo "== Info.plist"
    plutil -p "$APP/Info.plist" | grep -E -A6 'UIBackgroundModes|BGTaskSchedulerPermittedIdentifiers'
    plutil -p "$APP/Info.plist" | grep -E 'NSBluetoothAlwaysUsageDescription|NSLocationWhenInUseUsageDescription|NSLocationAlwaysAndWhenInUseUsageDescription|NSMotionUsageDescription|BearoundAppDelegateProxyEnabled'
    ;;
  ios-device)
    echo "Xcode project written to $DIR/Builds/ios-device. Open it in Xcode to sign and run."
    ;;
esac
