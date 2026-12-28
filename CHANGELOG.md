# Changelog

## Unreleased

- The BeAroundScan test player now shows permissions, scan controls, live beacons, native retry batches and session events on Android and iOS.
- The test player separates iOS Location and Bluetooth sightings, zone transitions and scan modes, with a comparison of unique beacons. Android shows BLE observations alongside location access.
- The test player now supports inertial scrolling and keeps the Log stable while you browse older detections.
- While Unity is paused, the dispatcher now retains at most 256 native events. Older events are released immediately, and pending responses keep their delivery order.
- `Bearound.RequestForegroundPermissions()` asks for the permissions the SDK needs while the app is in use and returns a `BearoundPermissions` result. On Android it shows the Nearby devices, Location and Notifications dialogs that apply to the OS version. On iOS it asks for Location "While Using the App" when it has not been decided yet.
- `Bearound.CheckPermissions()` reads the same state without showing a dialog.
- New `BearoundPermissions` type with `CanScan`, `Bluetooth`, `BluetoothAdvertise`, `Location`, `NearbyWifiDevices` and `Notifications`.

## 0.1.0

- Initial release.
- C# API: `Configure`, `StartScanning`, `StopScanning`, `IsScanning` and the `OnScanningStateChanged`, `OnError` and `OnBeaconsUpdated` events.
- Android and iOS native bridges backed by the BeAround native SDKs.
- Editor tooling: Android dependency resolution through the External Dependency Manager and an iOS post-process step for Info.plist and framework embedding.
