#!/bin/zsh
# Builds BearoundUnityBridge.xcframework into Runtime/Plugins/iOS/.
set -euo pipefail

HERE="${0:A:h}"
OUT="$HERE/build"
DEST="$HERE/../../Runtime/Plugins/iOS/BearoundUnityBridge.xcframework"

cd "$HERE"
/opt/homebrew/bin/xcodegen generate

rm -rf "$OUT"
mkdir -p "$OUT"

archive() {
  local name="$1" destination="$2" archs="$3"
  xcodebuild archive \
    -project BearoundUnityBridge.xcodeproj \
    -scheme BearoundUnityBridge \
    -configuration Release \
    -destination "$destination" \
    -archivePath "$OUT/$name.xcarchive" \
    -derivedDataPath "$OUT/DerivedData" \
    ARCHS="$archs" ONLY_ACTIVE_ARCH=NO \
    SKIP_INSTALL=NO BUILD_LIBRARY_FOR_DISTRIBUTION=YES \
    CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO CODE_SIGN_IDENTITY=""
}

archive ios "generic/platform=iOS" "arm64"
archive ios-simulator "generic/platform=iOS Simulator" "arm64 x86_64"

rm -rf "$DEST"
xcodebuild -create-xcframework \
  -framework "$OUT/ios.xcarchive/Products/Library/Frameworks/BearoundUnityBridge.framework" \
  -framework "$OUT/ios-simulator.xcarchive/Products/Library/Frameworks/BearoundUnityBridge.framework" \
  -output "$DEST"

# ABI descriptors record absolute source paths: make them relative to the repository.
ROOT="${HERE:h:h}"
ESCAPED_ROOT="${ROOT//\//\\/}\\/"
for descriptor in "$DEST"/*/BearoundUnityBridge.framework/Modules/BearoundUnityBridge.swiftmodule/*.abi.json; do
  ESCAPED_ROOT="$ESCAPED_ROOT" perl -pi -e 's/\Q$ENV{ESCAPED_ROOT}\E//g' "$descriptor"
done

for binary in "$DEST"/*/BearoundUnityBridge.framework/BearoundUnityBridge; do
  shasum -a 256 "$binary"
done
