# BeAround SDK for Unity

Detect nearby BeAround beacons in a Unity app on Android or iOS. Subscribe to C# events for sightings and scan state. The native SDK handles Bluetooth, location when available, offline storage and uploads.

[Install](#install) · [First scan](#first-scan) · [Permissions](#permissions) · [Background behavior](#background-behavior) · [Test on a device](Documentation~/device-testing.md) · [Changelog](CHANGELOG.md)

## Install

Use Unity 6000.3 LTS or later with the target platform's build support. For a live test, have a business token, a compatible beacon and a physical device ready.

In **Window → Package Manager**, choose **Add package from git URL** and paste the following URL. Git must have access to the repository.

```text
https://github.com/Bearound/bearound-unity-sdk.git
```

| Target | Native SDK | Project setup |
| --- | --- | --- |
| Android ARM64 | [3.18.1](https://github.com/Bearound/bearound-android-sdk/tree/v3.18.1) | In **Player Settings → Publishing Settings**, enable the custom main Gradle template, settings Gradle template and Gradle properties template. Unity installs External Dependency Manager 2.2.0, which resolves the SDK from JitPack. |
| iOS 15+ | [3.18.0](https://github.com/Bearound/bearound-ios-sdk/tree/v3.18.0) | Export to Xcode. The package adds the two XCFrameworks, background modes and missing usage descriptions. Review the descriptions for your app, sign and run on a device. |

**Trying the SDK before adding it to a game?** The [BeAroundScan test player](Documentation~/device-testing.md) is a standalone Unity project in this repository. It uses the same native bridges as your app.

## First scan

Save the script below as `BeaconExample.cs`, attach it to one active GameObject and set **Business Token** in the Inspector using your test configuration. Keep credentials out of version control. This example requests foreground permissions on first launch. In your app, call the permission helper when the user enables the feature.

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

## Verify the integration

| What to check | Evidence | If it is missing |
| --- | --- | --- |
| Native bridge loaded | Player log contains `[BearoundUnity] handshake ok` with the platform and native version | Check Android dependency resolution or iOS framework embedding. The Editor uses a stub. |
| Scan started | `IsScanning()` returns true or `OnScanningStateChanged` reports true | Check `CanScan`, the Bluetooth radio and `OnError`. Awaiting `StartScanning()` confirms the command was accepted. |
| Beacon detected | `OnBeaconsUpdated` delivers a nonempty list | Put a known BeAround beacon in range and check its major and minor. |
| Data sent | The native SDK reports a successful sync for a nonempty batch | Check the test token, connectivity and **Retry Queue**. Verify the observation in your receiving system if you need end-to-end confirmation. |

## Permissions

Use `await Bearound.CheckPermissions()` to read the current state without a dialog, including after a return from Settings. Use `await Bearound.RequestForegroundPermissions()` to request missing foreground permissions.

| Platform | What makes `CanScan` true |
| --- | --- |
| Android 12+ | Nearby devices permission for Bluetooth scanning |
| Android 10 and 11 | Precise location |
| Older supported Android versions | Precise or approximate location |
| iOS | Bluetooth access is allowed or undecided, or Location Services are enabled and the app has precise location access |

On Android, the helper can request Nearby devices, Location and Notifications according to the OS and target SDK. Notifications are optional for scanning. When the OS stops showing a denied permission dialog, the user can change it in app settings.

On iOS, the helper asks for **When In Use** if location is undecided. Bluetooth may prompt separately during native initialization. The app owns any upgrade to **Always** and any notification request. **Allow Once** can expire between sessions.

Concurrent callers share one permission request. After five minutes without an answer, or when iOS returns from background, the helper can return a snapshot. Check again after a decision. Outside a supported player, `Bearound.IsSupported` and the permission flags are false.

### Location in an upload

`permissions.Location` means the OS granted access. A beacon upload includes coordinates only when the native collector has a usable position. Android ignores cached fixes older than ten minutes. iOS reads the location available from Core Location. A background upload may contain beacons without coordinates. Check the fix timestamp separately from the sighting time.

`BearoundBeacon.Accuracy` estimates distance to the beacon in meters. It describes the beacon observation. The C# configuration exposes `BusinessToken` and `ScanPrecision`. Separate native collection switches for location, Wi-Fi and advertising identifiers use their native defaults.

## Background behavior

- **App paused**. The native SDK may keep scanning and uploading while Unity is paused. The dispatcher retains up to 256 recent native events and preserves pending responses in order.
- **App resumed**. Check permissions and scan state again. Callback receipt time can differ from `BearoundBeacon.TimestampMs`, the detection time in Unix milliseconds.
- **Process terminated**. A supported OS event can start the native layer before Unity starts. Relaunch depends on the platform, permissions and termination reason. Test a system termination and a user dismissal separately.
- **iOS background setup**. Region monitoring needs Always authorization and Precise Location. The Unity export disables the app delegate proxy by default. Integrate silent push separately if your app uses it.

## BeAround Scan test player

The Unity sample follows the [Android diagnostic app](https://github.com/Bearound/bearound-android-sdk/tree/v3.18.1/BearoundScan).

<p align="center">
  <img src="Documentation~/screenshots/ios-scan.png" width="30%" alt="iPhone showing permissions, active scan settings and a successful two-beacon sync">
  <img src="Documentation~/screenshots/android-pending.png" width="30%" alt="Android test beacon with a new pending detection after the last successful sync">
  <img src="Documentation~/screenshots/ios-log.png" width="30%" alt="iPhone log grouped by minute showing foreground, background, terminated and unclassified observations">
</p>

A successful sync and a **Pending** beacon can appear together. Compare the latest detection time (**Det.**) with the last sync for that beacon (**Sync**). A newer observation can already be waiting for the next upload.

| Screen | What to look for |
| --- | --- |
| **Beacons** | Check location and Bluetooth permissions, scan mode, last sync count and result, and geofence events. Scroll to pin a beacon and compare **Pending** and **Synced**. |
| **Log** | Inspect sightings individually or by minute. Filter by **FG**, **BG**, **Terminated**, iBeacon or Service UUID. The app uses detection timestamps, so queued events can keep their original state after resume. |
| **Configurações do SDK** | Review the native version, change scan precision or inspect the native retry queue. |

**Terminated** identifies a recorded native detection after a background process start and before the first app screen appeared. The OS has to grant execution for that to happen. A question mark means the log lacks enough evidence to assign a state.

[Build and run the test player](Documentation~/device-testing.md) · [Bridge protocol](Documentation~/protocol.md) · [License](LICENSE.md)
