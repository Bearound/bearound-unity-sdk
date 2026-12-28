#!/bin/zsh
# Builds the Objective-C harness for the iOS simulator and runs it on a dedicated device.
# Usage: [PERMISSION=grant|revoke|reset] run.sh [late]   ("late" boots the variant that bootstraps from a launch notification)
set -euo pipefail

HERE="${0:A:h}"
PLUGINS="$HERE/../../../Runtime/Plugins/iOS"
VARIANT="${1:-early}"
BUILD="$HERE/build/$VARIANT"
APP="$BUILD/Harness.app"
SDK="$(xcrun --sdk iphonesimulator --show-sdk-path)"
SLICE="ios-arm64_x86_64-simulator"
DEVICE_NAME="${DEVICE_NAME:-BearoundUnityProof}"
BUNDLE_ID="io.bearound.unity.harness"

DEFINES=()
[[ "$VARIANT" == "late" ]] && DEFINES=(-DLATE_BOOTSTRAP=1)

rm -rf "$BUILD"
mkdir -p "$APP/Frameworks"

xcrun --sdk iphonesimulator clang -fobjc-arc -arch arm64 -mios-simulator-version-min=15.0 \
  -isysroot "$SDK" "${DEFINES[@]}" \
  -F "$PLUGINS/BearoundSDK.xcframework/$SLICE" \
  -F "$PLUGINS/BearoundUnityBridge.xcframework/$SLICE" \
  -framework UIKit -framework Foundation \
  -framework BearoundSDK -framework BearoundUnityBridge \
  -Wl,-rpath,@executable_path/Frameworks \
  -o "$APP/Harness" "$HERE/main.m"

cp -R "$PLUGINS/BearoundSDK.xcframework/$SLICE/BearoundSDK.framework" "$APP/Frameworks/"
cp -R "$PLUGINS/BearoundUnityBridge.xcframework/$SLICE/BearoundUnityBridge.framework" "$APP/Frameworks/"
cp "$HERE/Info.plist" "$APP/Info.plist"

for framework in "$APP"/Frameworks/*.framework; do codesign --force --sign - "$framework"; done
codesign --force --sign - "$APP"

# A dedicated device, so nothing else on the machine is disturbed.
UDID="$(xcrun simctl list devices | grep -F "$DEVICE_NAME (" | head -1 | sed -E 's/.*\(([0-9A-F-]{36})\).*/\1/' || true)"
if [[ -z "$UDID" ]]; then
  UDID="$(xcrun simctl create "$DEVICE_NAME" "iPhone 17")"
fi
echo "device $UDID"
xcrun simctl boot "$UDID" 2>/dev/null || true
xcrun simctl bootstatus "$UDID" -b >/dev/null

xcrun simctl terminate "$UDID" "$BUNDLE_ID" 2>/dev/null || true
xcrun simctl install "$UDID" "$APP"
# PERMISSION=grant|revoke|reset sets the location state for the app before launch.
if [[ -n "${PERMISSION:-}" ]]; then xcrun simctl privacy "$UDID" "$PERMISSION" location "$BUNDLE_ID"; fi

LOG="$BUILD/run.log"
STARTED="$(date "+%Y-%m-%d %H:%M:%S")"
xcrun simctl launch "$UDID" "$BUNDLE_ID"
sleep 12
xcrun simctl terminate "$UDID" "$BUNDLE_ID" 2>/dev/null || true
# NSLog and the SDK's own logging, plus anything the system reports as an error for the app.
xcrun simctl spawn "$UDID" log show --start "$STARTED" --style compact --predicate 'process == "Harness" AND (NOT subsystem BEGINSWITH "com.apple" OR eventMessage CONTAINS "BGTask" OR messageType == "error" OR messageType == "fault")' > "$LOG" 2>&1
xcrun simctl shutdown "$UDID"

cat "$LOG"
