# BeAround SDK for Unity

Beacon detection for Unity on Android and iOS, backed by the native BeAround SDKs. The C# API runs on the main thread and returns `Task`s that can be awaited from any MonoBehaviour.

The [Android SDK](https://github.com/Bearound/bearound-android-sdk/tree/v3.18.1) is resolved through Gradle. The [iOS SDK](https://github.com/Bearound/bearound-ios-sdk/tree/v3.18.0) ships as an XCFramework. These SDKs handle Bluetooth, device location and uploads. Both report `sdk.technology = "unity"`. Check the player log for `[BearoundUnity] handshake ok` and the loaded native version.

## Requirements

- Unity 6000.3 LTS or newer
- Android (arm64) or iOS 15.0 or newer
- `com.unity.external-dependency-manager` 2.2.0 (installed automatically as a package dependency)

## Install

In the Package Manager choose **Add package from git URL** and enter:

```
https://github.com/Bearound/bearound-unity-sdk.git
```

On Android, enable the custom Gradle templates (`mainTemplate.gradle`, `settingsTemplate.gradle`, `gradleTemplate.properties`) in **Player Settings > Publishing Settings**. The External Dependency Manager adds the native SDK to the Gradle build. On iOS the package updates `Info.plist` and embeds the native frameworks when you build.

## Quick start

```csharp
using System.Collections.Generic;
using BearoundSDK;
using UnityEngine;

public class BeaconExample : MonoBehaviour
{
    void OnEnable()
    {
        Bearound.OnError += ReportError;
        Bearound.OnBeaconsUpdated += ReportBeacons;
    }

    void OnDisable()
    {
        Bearound.OnError -= ReportError;
        Bearound.OnBeaconsUpdated -= ReportBeacons;
    }

    void ReportError(BearoundError error) => Debug.LogWarning(error.Message);
    void ReportBeacons(IReadOnlyList<BearoundBeacon> beacons) => Debug.Log($"beacons={beacons.Count}");

    async void Start()
    {
        if (!Bearound.IsSupported) return;

        try
        {
            await Bearound.Configure(new BearoundConfig { BusinessToken = "YOUR_BUSINESS_TOKEN" });
            var permissions = await Bearound.RequestForegroundPermissions();
            if (this != null && isActiveAndEnabled && permissions.CanScan)
                await Bearound.StartScanning();
        }
        catch (BearoundException error)
        {
            Debug.LogWarning($"{error.Code} {error.Message}");
        }
    }
}
```

Events and task continuations run on the Unity main thread. While the player is paused, the dispatcher retains the newest 256 events. Responses to pending calls stay in order.

Completion of `StartScanning()` means the native SDK accepted the command. Check `IsScanning()` for the current state, `OnError` for asynchronous failures and `OnBeaconsUpdated` for actual sightings.

## Permissions

`Bearound.RequestForegroundPermissions()` requests foreground permissions for scanning and related features. The returned `CanScan` describes permission eligibility. The radio also needs to be on and a supported beacon must be in range.

**Android.** A single request shows the system dialogs for **Nearby devices**, **Location** and **Notifications**. The request covers what is still missing (precise location is asked together with approximate location), and the call returns right away when everything is already granted. On Android 11 and newer, a permission the person declined twice is no longer shown by the system, and the app's settings are where the person changes it. `Location` is `true` with either precise or approximate location. The Notifications dialog is part of the request on Android 13 and newer, in apps that target API 33 or newer.

- Android 12 and newer: `CanScan` follows the Nearby devices permission (`Bluetooth`).
- Android 10 and 11: `CanScan` follows precise location.
- Android 9 and older: `CanScan` follows `Location`.

**iOS.** The call requests When In Use if location is undecided. Allow Once can expire between sessions. Bluetooth authorization can appear separately when the native SDK initializes at launch. `CanScan` is true if Bluetooth is allowed or undecided, or if Location Services are enabled and the app has precise location access. `Notifications` reads the current setting and falls back to false after two seconds. The foreground helper does not request Always or notification authorization.

`Bearound.CheckPermissions()` reads the same state without showing a dialog, for example to decide whether to show your own explanation before asking.

```csharp
var permissions = await Bearound.CheckPermissions();
Debug.Log(permissions); // canScan=True bluetooth=True ...
```

Good to know:

- Calls to `RequestForegroundPermissions()` made while a request is on screen share that request and its result.
- A request left unanswered returns the state at that moment after five minutes, and on iOS also when the app comes back from the background. Call `CheckPermissions()` to read the final answer.
- In the Editor and on other platforms every flag is `false`. `Bearound.IsSupported` tells that case apart.

Call both methods from the Unity main thread.

## Location and device checks

`permissions.Location` reports authorization. An ordinary beacon upload can include an optional `location` object when the native SDK has a usable cached position. Android ignores fixes older than ten minutes. iOS reads the position available from CoreLocation. Check the fix timestamp independently of the beacon timestamp. The C# beacon's `Accuracy` is estimated distance to the beacon.

The C# configuration exposes `BusinessToken` and `ScanPrecision`. Native collection switches use their defaults. A host that needs separate opt-outs for coordinates, Wi-Fi or advertising identifiers cannot set them through this C# configuration.

To verify an integration, use a physical device and a known beacon.

1. Build the proof app with `TestProject~/build.sh android` or `TestProject~/build.sh ios-device`. For a live sync test, supply your test business token in the ignored file `TestProject~/Assets/Resources/bearound-proof-token.txt`. Keep credentials and test builds private.
2. Compare `before_request` and `after_request` with the system settings. On Android 12 or newer, check that denying Nearby devices prevents the proof app from starting a scan.
3. Allow Bluetooth and test with Location denied, then with Location allowed. Check for beacon callbacks and inspect new uploads separately. The proof app leaves Unity's location service off so it cannot populate the cache itself.
4. Return from Settings and check the refreshed permissions. On iOS, the proof app offers a separate native Always request for background testing. The Unity package only requests foreground location.
5. Background and reopen the app. Compare native activity with callbacks after resume. The default iOS export disables the app delegate proxy. Integrate push separately if your app needs silent notifications.

## License

See `LICENSE.md`.
