# Test BeAroundScan on a device

[Unity SDK](../README.md) · [Bridge protocol](protocol.md)

Clone the [SDK repository](https://github.com/Bearound/bearound-unity-sdk) to run the sample and checks. The registry package omits the test project and native build sources. For a live sync, place a test business token in `TestProject~/Assets/Resources/bearound-proof-token.txt` before building. The path is ignored by Git. Keep test builds private because the asset is bundled with the app.

## Verify the Unity package

From the repository root, run the checks with Python 3 and an activated Unity Editor. Set `UNITY` to the editor executable if you use a nonstandard installation. The checks compile the README example in a temporary project and exercise the source cards, detection log and scrolling with synthetic sightings. No device or business token is needed.

```sh
python3 TestProject~/Checks/verify.py
python3 TestProject~/Checks/verify.py --git
python3 TestProject~/Checks/verify.py --openupm
```

The first command tests the checkout. The second checks the [README Git tag](../README.md#installation) against the resolved commit. The third installs the version from OpenUPM after it is indexed. To check a release archive before publication, use `--tarball /path/to/io.bearound.sdk-0.1.0.tgz`. Each check verifies that the package brings in External Dependency Manager and detects missing asset metadata.

For the managed queue stress test on macOS, run `./TestProject~/Checks/measure-queue.sh`. Set `UNITY_MONO` to the editor's `MonoBleedingEdge` directory if needed. The standalone probe uses minimal Unity stubs, injects 10,000 events without draining and checks that the newest 256 survive and the response arrives within five drain calls. Its retained heap estimate varies between runs.

## Build the sample

From the repository root on macOS, choose one target. Set `UNITY` to your editor executable if it differs from the one in [build.sh](https://github.com/Bearound/bearound-unity-sdk/blob/main/TestProject~/build.sh).

```sh
./TestProject~/build.sh android
./TestProject~/build.sh ios-device
```

The Android build writes `TestProject~/Builds/android/proof.apk`. The iOS build exports an Xcode project to `TestProject~/Builds/ios-device`. Open the generated workspace if one exists. Choose your development team, sign the app and run on a connected iPhone. Setting `BEAROUND_PROOF_TEAM` also enables the signed command-line build.

## First run

To verify an integration, use a physical device and a known beacon.

1. Launch the installed app and check the native SDK version under **Configurações do SDK**.
2. Compare `before_request` and `after_request` with the system settings. On Android 12 or newer, check that denying Nearby devices prevents the proof app from starting a scan.
3. Allow Bluetooth and test with Location denied, then with Location allowed. Check for beacon callbacks and inspect new uploads separately. The proof app leaves Unity's location service off so it cannot populate the cache itself.
4. Return from Settings and check the refreshed permissions. On iOS, the proof app offers a separate native Always request for background testing. The Unity package only requests foreground location.
5. Background and reopen the app. Compare native activity with callbacks after resume. The default iOS export disables the app delegate proxy. Integrate push separately if your app needs silent notifications.

## Explore the dashboard

The Portuguese interface follows the [Android BearoundScan module](https://github.com/Bearound/bearound-android-sdk/tree/v3.18.1/BearoundScan) and the [iOS BeAroundScan dashboard](https://github.com/Bearound/bearound-ios-sdk/tree/v3.18.0/BeAroundScan). The dashboard and its native diagnostics live in the test project.

- **Beacons** shows permissions, scan state, the last sync and **Debug Geofence**. Before a zone transition, the card shows `DETECTANDO` when the latest snapshot includes sightings or `Sem evento` otherwise. Tap **Detalhes** for scan mode and configured intervals. **Eventos** opens the comparison view with the last 60 session messages and Unity receipt times. An empty registration sync does not demonstrate beacon delivery.
- **Pending / Synced** groups the latest snapshot using the SDK's `AlreadySynced` flag. Tap a beacon to pin it within its section. Sort by signal strength or major/minor. Scan state and pinning are local to the current session.
- **Configurações do SDK** shows the native SDK version. The test player starts at HIGH with a 100-batch limit. Apply changes to update native configuration. **Consultar lotes pendentes** reads the native upload queue on demand. Some batches expose only a total. This queue is independent of the Unity event backlog. On iOS the location upgrade to Always is a separate action.
- **Log** shows up to 1,200 observations, merging repeated sightings of the same beacon within a second. Select **Detalhado** or **Por Minuto**, then filter by state or source. Live observations continue to accumulate as you scroll. Return to the top and let go to see the newest entries. **Limpar** clears the in-memory log. The UI does not store a full audit trail across process deaths.

### Compare Location and Bluetooth

Tap **Abrir Debug · Dois Olhos** or either geofence card. On iOS, the green **Location** card counts sightings whose native discovery sources include `coreLocation`. The orange **Bluetooth** card counts `serviceUUID` or `name`. The same beacon may appear in both. A CoreLocation sighting identifies a beacon detection source. Check the native payload separately to verify that it included device coordinates.

- **Agora** counts observations in the latest snapshot. **Total** counts distinct UUID, major and minor combinations seen by that source in the current session.
- **Ambos** is the overlap between the source totals. The percentages use all distinct beacons in either source as the denominator. **Limpar** restarts the comparison from the current snapshot.
- **Entrou**, **Saiu** and **Entradas** reflect independent native zone events received by Unity. Their times reflect callback delivery. After process restoration the SDK can remember a Bluetooth zone without firing another entry. **DETECTANDO** shows that a source has sightings while its zone state is unconfirmed. Scan cadence describes the native mode. The OS can delay callbacks.
- On Android, beacon sightings come from BLE. The Location panel shows permission status only. The Bluetooth panel counts non-stale sightings and shows the SDK's beacon region events. An iBeacon frame does not imply a separate location scanner.

On iOS an app can report provisional Always while Settings still shows While Using. Confirm **Always** and **Precise Location** in the app's iOS Settings before running the background comparison.

### Verify a silent push separately

The default player has no APNs entitlement, no remote notification background mode and no automatic app delegate proxy. The **Notificações** row reports permission for user-visible notifications. It cannot establish delivery of a background push.

For an app that has integrated push, confirm the signed app has `aps-environment` and the `remote-notification` background mode. Check token registration and the host's delegate forwarding or explicitly configured SDK proxy. Use a test device token for the same APNs environment. With the app in the background, send a [background update](https://developer.apple.com/documentation/usernotifications/pushing-background-updates-to-your-app) with `aps.content-available` set to `1` and the top-level `bearound` key set to `true`. Verify receipt, the SDK's `silent_push` scan, the completion handler and the sync result independently. A BLE restoration, region event or successful sync by itself does not prove APNs delivery.

### Reading lifecycle labels

| Label | Evidence |
| --- | --- |
| FG | The detection timestamp falls in an active Unity interval. |
| BG | The detection timestamp falls between a Unity pause and its resume. System dialogs can also pause Unity. |
| Terminated | A new process started without a foreground screen and the native layer recorded the sighting before the first foreground transition. This label describes a relaunch window. It cannot identify the reason the preceding process ended. |
| ? | Missing or invalid timestamp, missing lifecycle history, or insufficient evidence to classify a pre-Unity sighting. |

On iOS the proof checks for a previous foreground session and a new process still running in the background after three seconds, before its first foreground transition. On Android 16 and later, the test provider matches process-start records with the first Activity. Earlier Android versions do not expose the component information used here. If no native observation reaches the bridge after relaunch, the app has no sighting to label.

While Unity is paused, callbacks can be delayed or evicted. Compare native logs with the in-app history before drawing conclusions about delivery. The configured sync interval can differ from observed upload times under adaptive sampling. Engine stripping is disabled only while building the test player to preserve the IMGUI skin. Managed stripping remains High.

## Lifecycle checks

1. Confirm the first live beacon and a successful native sync. Record the process ID and location authorization separately.
2. Background the app for at least a minute. Check the native log during that interval. Reopen the app and check whether callbacks resume in the same process. Stop scanning and repeat to verify the manual stop is respected.
3. With scanning enabled again, record the PID and terminate only the background test process. Observe before opening the app. A new PID, launch state and successful native sync establish different facts. On iOS the test app records lifecycle markers in `Documents/proof-marks.log`. A launch with no Unity callbacks can still contain native activity.
4. Test swiping the app away separately. On Android also check Force stop and an explicit relaunch. OS scheduling, permissions and the reason for termination can change the outcome. Never depend on a guaranteed restart. Keep diagnostic logs and builds containing test credentials private.
