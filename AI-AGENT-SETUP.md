# BeAround Unity SDK AI agent setup prompt

Copy the block below into Claude Code, Cursor or Copilot with your Unity project open. Read the [SDK README](README.md) for the supported C# API and [device testing guide](Documentation~/device-testing.md) for the diagnostic player.

```text
Integrate the BeAround Unity SDK into this Unity app for its selected Android
and iOS targets. Read the SDK README and actual project configuration first.
Use the public C# API from BearoundSDK. Complete the work and verify on available
devices. Preserve unrelated project configuration and existing integrations.

1. Confirm Unity 6000.3 LTS or later, platform build modules, Android architecture
   and minimum SDK, or the iOS deployment target and signing configuration.
   Unity 6000.3 requires Android API 25+, and the iOS bridge requires iOS 15+.
   Install io.bearound.sdk 0.1.0 using one Unity Package Manager source.
   For OpenUPM, scope io.bearound.sdk to https://package.openupm.com.
   For Git, use https://github.com/Bearound/bearound-unity-sdk.git#v0.1.0
   Keep an existing approved newer version. Verify Packages/packages-lock.json.
   The package declares
   com.unity.external-dependency-manager 2.2.0 from Unity's package registry.
   Verify the installed package rather than installing another EDM4U copy.

2. On Android, enable the custom main Gradle, settings Gradle and Gradle
   properties templates under Publishing Settings. Resolve the declared native
   dependency from Editor/BearoundDependencies.xml. Inspect Gradle output and the
   merged manifest. Verify BLUETOOTH_SCAN retains neverForLocation. Preserve the
   app's existing permissions. Do not add ACCESS_BACKGROUND_LOCATION solely to
   make beacon detection work.

3. On iOS, export and inspect the generated Xcode project. Check that both
   BearoundSDK.xcframework and BearoundUnityBridge.xcframework are linked and
   embedded. Inspect UIBackgroundModes, BGTaskSchedulerPermittedIdentifiers and
   the Bluetooth, location and motion usage descriptions added by the package.
   Adapt descriptions to the actual app. The package registers background tasks
   and forwards its background URLSession callback through Unity's native hook.
   BearoundAppDelegateProxyEnabled defaults to false. Preserve existing app
   delegate integrations. Push tokens, silent push and notification tracking
   require separate native integration if the app uses them. For silent push,
   enable Push Notifications and include remote-notification in UIBackgroundModes.

4. Obtain the business token through the app's existing private configuration.
   Never commit credentials or print tokens, raw positions or device identifiers.
   Configure once, subscribe to OnBeaconsUpdated, OnScanningStateChanged and
   OnError before starting, and unsubscribe with the matching lifecycle.
   Use the README BeaconExample as a compilable reference. Call the API on the
   Unity main thread and handle BearoundException and invalid arguments.

5. Read CheckPermissions without dialogs. RequestForegroundPermissions should
   run when the user enables scanning. Respect denial and check CanScan before
   starting. Refresh the snapshot after returning from Settings. CanScan reports
   native permission readiness and does not establish a working Bluetooth radio
   or background execution. The iOS helper requests When In Use. If the existing
   product requires Always, implement its separate native authorization flow and
   validate both Always and Precise Location in system settings. Notifications
   and background upgrades are outside the public C# permission helper on iOS.

6. Configure BusinessToken and optional ScanPrecision only. The package exposes
   High, Medium and Low, with null preserving the native default. Do not invent
   C# APIs for native collection switches, push, queue inspection or metadata.
   Call StopScanning when the user disables scanning. Removing a listener does
   not stop the native SDK.

7. Build release players for the selected targets. Check the BearoundUnity
   handshake and actual native SDK version. Query IsScanning after start, verify
   sightings from a known physical beacon, and inspect native sync results and
   the receiving system separately. The Unity Editor and simulator permission
   checks do not establish physical BLE reception.

8. Verify denial, permission changes, foreground capture, background and resume.
   Test manual scan stop, a controlled process termination and app-switcher
   dismissal separately. Record PID and native launch evidence before reopening.
   Relaunch depends on OS scheduling, permission and termination reason. Do not
   claim guaranteed execution after force quit. Record native work separately
   from callbacks delivered when Unity resumes.

9. Use the BeAroundScan test player when diagnostic UI is useful. It displays
   Pending and Synced, native sync information, permissions and lifecycle filters.
   Follow Documentation~/device-testing.md. Internal sample helpers are outside
   the public integration API. Keep test builds containing a token private.

10. Report the files changed, checks actually run and evidence for each scenario.
    Identify checks blocked by unavailable devices or signing. Separate beacon
    detection, usable coordinate collection, native upload acceptance and receiver
    persistence. Keep all diagnostics sanitized.
```
