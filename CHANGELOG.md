# Changelog

## 0.1.0

- Initial release.
- C# API: `Configure`, `StartScanning`, `StopScanning`, `IsScanning` and the `OnScanningStateChanged`, `OnError` and `OnBeaconsUpdated` events.
- Android and iOS native bridges backed by the BeAround native SDKs.
- Editor tooling: Android dependency resolution through the External Dependency Manager and an iOS post-process step for Info.plist and framework embedding.
