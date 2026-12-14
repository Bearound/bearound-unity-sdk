# BeAround SDK for Unity

Beacon detection for Unity on Android and iOS, backed by the native BeAround SDKs. The C# API runs on the main thread and returns `Task`s that can be awaited from any MonoBehaviour.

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
using BearoundSDK;
using UnityEngine;

public class BeaconExample : MonoBehaviour
{
    async void Start()
    {
        Bearound.OnScanningStateChanged += scanning => Debug.Log($"scanning={scanning}");
        Bearound.OnError += error => Debug.LogWarning(error.Message);
        Bearound.OnBeaconsUpdated += beacons => Debug.Log($"beacons={beacons.Count}");

        await Bearound.Configure(new BearoundConfig { BusinessToken = "YOUR_BUSINESS_TOKEN" });
        await Bearound.StartScanning();
    }
}
```

Events and task continuations run on the Unity main thread. Check `Bearound.IsSupported` before use in code that also runs in the Editor or on other platforms.

## License

See `LICENSE.md`.
