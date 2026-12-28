# 🐻 BeAround Unity SDK

[![Unity](https://img.shields.io/badge/Unity-6000.3%20LTS-black.svg)](package.json)
[![Platforms](https://img.shields.io/badge/Platforms-Android%20%7C%20iOS-blue.svg)](#requirements)
[![License](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE.md)

C# SDK for Unity that detects nearby BeAround BLE beacons through the native Android and iOS SDKs. The native layer handles scanning, available location data, offline storage and uploads.

> **Example app** [BeAroundScan test player](Documentation~/device-testing.md) runs the same native bridges used by an integrated Unity app. Its dashboard follows the dedicated Android `BearoundScan` module.

> [!TIP]
> **⚡ Set it up with an AI agent.** Give the [integration prompt](AI-AGENT-SETUP.md) to Claude Code, Cursor or Copilot with your Unity project open.

[![Agent setup prompt](https://img.shields.io/badge/Agent_setup_prompt-open_%26_copy-2563eb?style=for-the-badge)](AI-AGENT-SETUP.md)

[Requirements](#requirements) · [Installation](#installation) · [AI setup](#set-up-with-an-ai-agent) · [Permissions](#permissions) · [Quick Start](#quick-start) · [Background](#background-scanning) · [API](#api-reference) · [Troubleshooting](#troubleshooting)

## What the SDK detects

The package exposes BeAround beacon sightings from the native SDKs as `BearoundBeacon` objects with UUID, major, minor, signal strength, proximity and a detection timestamp. `AlreadySynced` reports the native snapshot's sync status.

Android and iOS have different radio APIs and background restrictions. iOS CoreBluetooth background matching needs the BeAround service advertisement. An iBeacon-only advertisement does not supply that service filter. See the [Android](https://github.com/Bearound/bearound-android-sdk/tree/v3.18.1) and [iOS](https://github.com/Bearound/bearound-ios-sdk/tree/v3.18.0) documentation for the packaged versions.

Validate with a physical BeAround beacon associated with your business and a known major and minor.

Unity exposes the tracking SDK. The [Android telemetry companion](https://github.com/Bearound/bearound-telemetry-android-sdk) requires a separate native integration.

## Requirements

- Unity 6000.3 LTS or later with the target platform's build support.
- An Android or iOS player with Bluetooth LE hardware. The Unity Editor uses a stub and cannot verify beacon reception.
- Android 7.1+ (API 25+) with Unity 6000.3, as defined by [Unity’s Android requirements](https://docs.unity.com/en-us/engine/6000.3/manual/platform-specific/android/introducing/requirements-and-compatibility). The native Android SDK and bridge have an API 23 minimum. Use the higher minimum required by your Unity version. The supplied test player builds ARM64.
- iOS 15+ for this package. The embedded native SDK supports iOS 13+, while the Unity bridge binary requires iOS 15+.
- macOS, Xcode and signing credentials for a physical iPhone build.
- Network access to resolve dependencies and send observations.
- A BeAround business token and a compatible beacon for live verification.

## Getting a business token

The business token associates uploads with your BeAround business. Obtain a test token from your BeAround contact or [admin@bearound.io](mailto:admin@bearound.io). Use a dedicated test configuration and keep the token out of version control and shared logs.

`Bearound.Configure` rejects an empty token with `ArgumentException`. A nonempty token is passed to the native SDK. Successful configuration and beacon reception do not prove that the backend accepted the token.

<a id="install"></a>

## Installation

Choose one source for `io.bearound.sdk` version `0.1.0`. Unity Package Manager installs the SDK and its dependencies. No separate npm or CocoaPods installation is required.

### Option 1. OpenUPM

1. Open **Edit → Project Settings → Package Manager → Scoped Registries** and add the registry below. If you already use OpenUPM, add the scope to the existing entry.
2. Click **Apply**, then open **Window → Package Manager**.
3. Choose **Install package by name** from the **+** menu. Enter `io.bearound.sdk` and version `0.1.0`, then click **Install**.

| Registry setting | Value |
| --- | --- |
| Name | OpenUPM |
| URL | `https://package.openupm.com` |
| Scope | `io.bearound.sdk` |

Check the [OpenUPM version list](https://openupm.com/packages/io.bearound.sdk/). If the version is still being indexed, use the Git tag below.

### Option 2. Git URL

With Git installed, open **Window → Package Manager** and select **Install package from git URL** from the **+** menu. Paste the tagged URL and click **Install**.

```text
https://github.com/Bearound/bearound-unity-sdk.git#v0.1.0
```

### Verify the installation

Confirm **BeAround SDK 0.1.0** appears under **In Project**. Commit `Packages/manifest.json` and `Packages/packages-lock.json` so other developers and CI use the same dependencies. If you switch sources, replace the existing `io.bearound.sdk` dependency.

| Target | Native SDK | Project setup |
| --- | --- | --- |
| Android ARM64 | [3.18.1](https://github.com/Bearound/bearound-android-sdk/tree/v3.18.1) | In **Player Settings → Publishing Settings**, enable the custom main Gradle template, settings Gradle template and Gradle properties template. The package declares External Dependency Manager 2.2.0 from Unity’s package registry. Confirm it resolves and run Android dependency resolution for the SDK from JitPack. |
| iOS 15+ | [3.18.0](https://github.com/Bearound/bearound-ios-sdk/tree/v3.18.0) | Export to Xcode. The package adds `BearoundSDK.xcframework` and `BearoundUnityBridge.xcframework`, background modes and missing usage descriptions. Review the descriptions for your app, sign and run on a device. |

The [Unity package version](package.json) and the native SDK versions are independent.

### Generated iOS configuration

The [iOS post-processor](Editor/BearoundIosPostProcessor.cs) adds the following entries to the exported app’s `Info.plist`, preserving existing usage descriptions.

| Entry | Added values |
| --- | --- |
| `UIBackgroundModes` | `bluetooth-central`, `location`, `fetch`, `processing` |
| `BGTaskSchedulerPermittedIdentifiers` | `io.bearound.sdk.sync`, `io.bearound.sdk.processing` |
| Usage descriptions | `NSBluetoothAlwaysUsageDescription`, `NSLocationWhenInUseUsageDescription`, `NSLocationAlwaysAndWhenInUseUsageDescription`, `NSMotionUsageDescription` |
| `BearoundAppDelegateProxyEnabled` | `false` when absent |

Review the resulting plist and descriptions against your app’s behavior. Declaring a mode or usage description does not grant OS authorization.

## Set up with an AI agent

Open [AI-AGENT-SETUP.md](AI-AGENT-SETUP.md), copy its prompt and paste it into your coding agent with your Unity project open. The prompt covers package installation, native build setup, permission handling and device checks.

## Permissions

Use `await Bearound.CheckPermissions()` to read the current state without a dialog, including after a return from Settings. Use `await Bearound.RequestForegroundPermissions()` to request missing foreground permissions.

| Platform | What makes `CanScan` true |
| --- | --- |
| Android 12+ | Nearby devices permission for Bluetooth scanning |
| Android 10 and 11 | Precise location |
| Older supported Android versions | Precise or approximate location |
| iOS | Bluetooth access is allowed or undecided, or Location Services are enabled and the app has precise location access |

`CanScan` describes the native permission readiness snapshot. It does not confirm an enabled Bluetooth radio, received advertisement or permission to run in the background. On iOS, undecided Bluetooth access can make it true before the system asks. Verify `IsScanning()`, `OnError` and live sightings separately.

On Android, the helper can request Nearby devices, Location and Notifications according to the OS and target SDK. Notifications are optional for scanning. When the OS stops showing a denied permission dialog, the user can change it in app settings.

On iOS, the helper asks for **When In Use** if location is undecided. Bluetooth may prompt separately during native initialization. The app owns any upgrade to **Always** and any notification request. **Allow Once** can expire between sessions.

Concurrent callers share one permission request. After five minutes without an answer, or when iOS returns from background, the helper can return a snapshot. Check again after a decision. Outside a supported player, `Bearound.IsSupported` and the permission flags are false.

> [!IMPORTANT]
> **Confirm Always in iOS Settings.** An app that requests Always first can receive [provisional Always authorization](https://developer.apple.com/documentation/corelocation/cllocationmanager/requestalwaysauthorization%28%29) while Settings still shows **While Using the App**. For a background test, open **Settings → Apps → your app → Location** and verify both **Always** and **Precise Location**.

### Location in an upload

`permissions.Location` means the OS granted access. A beacon upload includes coordinates only when the native collector has a usable position. Android ignores cached fixes older than ten minutes. iOS reads the location available from Core Location. A background upload may contain beacons without coordinates. Check the fix timestamp separately from the sighting time.

`BearoundBeacon.Accuracy` estimates distance to the beacon in meters. It describes the beacon observation. The C# configuration exposes `BusinessToken` and `ScanPrecision`. Separate native collection switches for location, Wi-Fi and advertising identifiers use their native defaults.

<a id="first-scan"></a>

## Quick Start

Save this script as `BeaconExample.cs`, attach it to one active GameObject and set **Business Token** in the Inspector using your test configuration. The example requests foreground permissions on first launch. In your app, call the helper when the user enables the feature.

```csharp
using System.Collections.Generic;
using BearoundSDK;
using UnityEngine;

public sealed class BeaconExample : MonoBehaviour
{
    [SerializeField] private string businessToken = "";

    void OnEnable()
    {
        Bearound.OnBeaconsUpdated += OnBeacons;
        Bearound.OnError += OnError;
    }

    void OnDisable()
    {
        Bearound.OnBeaconsUpdated -= OnBeacons;
        Bearound.OnError -= OnError;
    }

    async void Start()
    {
        if (!Bearound.IsSupported) return;
        if (string.IsNullOrWhiteSpace(businessToken))
        {
            Debug.LogWarning("Set a BeAround business token before scanning.");
            return;
        }

        try
        {
            await Bearound.Configure(new BearoundConfig
            {
                BusinessToken = businessToken,
                ScanPrecision = BearoundScanPrecision.High
            });
            if (this == null || !isActiveAndEnabled) return;

            var permissions = await Bearound.RequestForegroundPermissions();
            if (this == null || !isActiveAndEnabled) return;
            if (!permissions.CanScan)
            {
                Debug.LogWarning("Review scan permissions in the system settings.");
                return;
            }

            await Bearound.StartScanning();
            Debug.Log($"Scanning = {await Bearound.IsScanning()}");
        }
        catch (BearoundException error)
        {
            Debug.LogWarning($"{error.Code} {error.Message}");
        }
    }

    void OnBeacons(IReadOnlyList<BearoundBeacon> beacons)
    {
        foreach (var beacon in beacons)
            Debug.Log($"Beacon {beacon.Major}.{beacon.Minor}  {beacon.Rssi} dBm");
    }

    void OnError(BearoundError error) => Debug.LogWarning(error.Message);
}
```

Call the API on Unity's main thread. The SDK can keep scanning across scenes. Unsubscribing removes a listener. Call `await Bearound.StopScanning()` when the user disables the feature.

### Verify the integration

| What to check | Evidence | If it is missing |
| --- | --- | --- |
| Native bridge loaded | Player log contains `[BearoundUnity] handshake ok` with the platform and native version | Check Android dependency resolution or iOS framework embedding. The Editor uses a stub. |
| Scan started | `IsScanning()` returns true or `OnScanningStateChanged` reports true | Check `CanScan`, the Bluetooth radio and `OnError`. Awaiting `StartScanning()` confirms the command was accepted. |
| Beacon detected | `OnBeaconsUpdated` delivers a nonempty list | Put a known BeAround beacon in range and check its major and minor. |
| Data sent | Native logs or the test player report a successful sync for a nonempty batch | Check the test token, connectivity and **Retry Queue**. Verify the observation in your receiving system if you need end-to-end confirmation. |

<a id="background-behavior"></a>

## Background scanning

- **App paused**. The native SDK may keep scanning and uploading while Unity is paused. The dispatcher retains up to 256 recent native events and preserves pending responses in order.
- **App resumed**. Check permissions and scan state again. Callback receipt time can differ from `BearoundBeacon.TimestampMs`, the detection time in Unix milliseconds.
- **Process terminated**. A supported OS event can start the native layer before Unity starts. Relaunch depends on the platform, permissions and termination reason. Test a system termination and a user dismissal separately.
- **iOS background setup**. Region monitoring needs Always authorization and Precise Location. The native Unity hook registers background tasks before engine startup and forwards the SDK’s background URLSession callback. The Unity export disables the app delegate proxy by default. Push token forwarding, silent push and notification tracking require separate native integration. For silent push, enable Push Notifications and add `remote-notification` to `UIBackgroundModes` in the exported Xcode app target.

A swipe in the iOS app switcher is a user force-quit. Test it separately from system termination. [Apple’s Bluetooth restoration rules](https://developer.apple.com/documentation/technotes/tn3115-bluetooth-state-restoration-app-relaunch-rules) distinguish the two. A new process ID shows that a process started. Check launch options, Bluetooth restoration callbacks and background URLSession delivery to identify the trigger.

Callback history is bounded and may omit older sightings after a long pause. Compare the native diagnostics with the Unity callback log when testing delivery. A native successful sync does not establish persistence in the receiving system.

<a id="bearound-scan-test-player"></a>

### BeAroundScan test player

The sample combines the [Android BeAroundScan dashboard](https://github.com/Bearound/bearound-android-sdk/tree/v3.18.1/BearoundScan) with the [native iOS app’s Location and Bluetooth panels](https://github.com/Bearound/bearound-ios-sdk/tree/v3.18.0/BeAroundScan).

<p align="center">
  <img src="Documentation~/screenshots/ios-scan.png" width="23%" alt="iPhone showing seven beacons, Always location access and a successful sync">
  <img src="Documentation~/screenshots/ios-sources.png" width="23%" alt="Seven beacons detected by both CoreLocation and Bluetooth, with one Location region entry">
  <img src="Documentation~/screenshots/android-pending.png" width="23%" alt="Android test beacon with a new pending detection after the last successful sync">
  <img src="Documentation~/screenshots/ios-log.png" width="23%" alt="iPhone log grouped by minute showing foreground, background, terminated and unclassified observations">
</p>

A successful sync and a **Pending** beacon can appear together. Compare the latest detection time (**Det.**) with the last sync for that beacon (**Sync**). A newer observation can already be waiting for the next upload.

| Screen | What to look for |
| --- | --- |
| **Beacons** | Check location and Bluetooth permissions, scan mode, last sync count and result, and geofence events. Scroll to pin a beacon and compare **Pending** and **Synced**. |
| **Dois Olhos** | On iOS, compare CoreLocation and Bluetooth sightings, shared beacons, zone changes and scan modes. On Android, the Location card reports app access and the Bluetooth card reports BLE detections. |
| **Retry Queue** | Inspect pending native upload batches independently of the live beacon list. |
| **Log** | Inspect sightings individually or by minute. Filter by **FG**, **BG**, **Terminated**, iBeacon or Service UUID. The app uses detection timestamps, so queued events can keep their original state after resume. |
| **SDK settings** (`Configurações do SDK` in the Portuguese UI) | Review the native version, change scan precision or inspect the native retry queue. |

**Terminated** identifies a recorded native detection after a background process start and before the first app screen appeared. The OS has to grant execution for that to happen. A question mark means the log lacks enough evidence to assign a state.

**DENTRO** means the source reported an entry or confirmed region membership. **DETECTANDO** means the latest snapshot has sightings without a confirmed zone transition. Bluetooth can resume an existing zone without another entry. A CoreLocation sighting alone does not confirm that device coordinates were sent.

[Build and run the test player](Documentation~/device-testing.md) for foreground, background, system termination and user dismissal checks. The guide also explains the separate iOS Always request and the evidence behind lifecycle labels.

## Configuration options

| C# setting | Behavior |
| --- | --- |
| `BusinessToken` | Required nonempty string passed to the native SDK. |
| `ScanPrecision` | Optional `BearoundScanPrecision.High`, `.Medium` or `.Low`. Leaving it unset preserves the native default. Native scheduling can adapt to app state. |

The test player exposes additional diagnostics, including native queue inspection. Those sample helpers are internal and are outside the public C# API. Location, Wi-Fi, advertising identifiers, push tokens and background permission upgrades have no public C# configuration method in this package. Review native defaults and your app's integration requirements before shipping.

## API Reference

Use the `BearoundSDK` namespace. Await methods from the Unity main thread and subscribe before starting a scan.

| Member | Purpose |
| --- | --- |
| `Bearound.IsSupported` | True in a supported Android or iOS player. |
| `Configure(BearoundConfig)` | Configure the native SDK. |
| `CheckPermissions()` | Read a `BearoundPermissions` snapshot without dialogs. |
| `RequestForegroundPermissions()` | Request supported foreground permissions. |
| `StartScanning()` / `StopScanning()` | Request a native scan state change. |
| `IsScanning()` | Query the current native scan state. |
| `OnBeaconsUpdated` | Receive an `IReadOnlyList<BearoundBeacon>`. |
| `OnScanningStateChanged` | Receive the reported scan state. |
| `OnError` | Receive asynchronous native errors as `BearoundError`. |

Awaited native failures use `BearoundException` with `Code` and `Message`. Invalid configuration arguments can throw `ArgumentException`. `BearoundBeacon.TimestampMs` is the Unix detection time in milliseconds. `IsStale` is Android-only and nullable. `DiscoverySources` is populated on iOS. `Accuracy` estimates beacon distance and does not represent coordinate accuracy.

See the [C# entry point](Runtime/Bearound.cs), [beacon model](Runtime/BearoundBeacon.cs), [permission snapshot](Runtime/BearoundPermissions.cs) and [native bridge protocol](Documentation~/protocol.md).

## Troubleshooting

| Symptom | Check |
| --- | --- |
| Nothing detected in the Editor | Build a player and use a physical beacon. The Editor runs a stub. |
| Android dependency resolution fails | Check Git access, EDM4U installation, the three enabled Gradle templates and JitPack connectivity. |
| iOS fails to load a framework | Check post-process logs and both XCFrameworks in the app's Embed Frameworks phase. |
| Scan command succeeds without sightings | Query `IsScanning()`, inspect `OnError`, check OS permissions and Bluetooth radio state, then verify a known nearby beacon. |
| iOS reports scanning but Location alone shows zero beacons | Confirm Precise Location, check the native region state and look for an entry. With Bluetooth permission denied, the Location fallback waits for an inside state or region entry before ranging. A successful sync of zero beacons can be device registration. |
| Upload lacks coordinates | Verify OS location access, fix availability and timestamp. Beacon reception alone does not establish a usable fix. |
| Beacon remains Pending | Compare its detection and sync times, native sync result, token, network and retry queue. |
| App does not restart after closing | Record the termination method and permissions. Observe native launch evidence before reopening. Relaunch depends on OS scheduling. |
| A lifecycle entry shows `?` | The test player lacks sufficient evidence to classify that sighting. |

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for package changes and the linked native release notes for platform behavior.

## License

Distributed under the [MIT License](LICENSE.md).

## Support

Report reproducible issues in the [Unity SDK repository](https://github.com/Bearound/bearound-unity-sdk/issues). Include Unity and native SDK versions, device and OS, permission state, steps and sanitized diagnostics. For account access or business tokens, contact your BeAround representative or [admin@bearound.io](mailto:admin@bearound.io).
