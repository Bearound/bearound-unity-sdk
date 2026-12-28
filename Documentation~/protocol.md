# Bridge protocol

Version: 1.

The C# facade talks to the native bridge through one channel that has the same shape on
Android and iOS. Every value that crosses it is a UTF-8 string.

## Transport

### Android

Class `io.bearound.unity.BearoundUnity` (static entry points):

```kotlin
@JvmStatic fun invoke(sessionId: String, requestId: String, action: String, argsJson: String)
@JvmStatic fun setSink(sessionId: String?, callback: BearoundUnityCallback?)
```

```kotlin
interface BearoundUnityCallback {
  fun onMessage(sessionId: String, kind: String, requestId: String, name: String, json: String)
}
```

### iOS

C functions compiled into the same binary as the Unity runtime:

```c
typedef void (*BearoundUnitySinkCallback)(const char *sessionId, const char *kind,
                                          const char *requestId, const char *name,
                                          const char *json);

void bearound_unity_invoke(const char *sessionId, const char *requestId,
                           const char *action, const char *argsJson);
void bearound_unity_set_sink(const char *sessionId, BearoundUnitySinkCallback callback);
```

They forward to the Objective-C visible class of the bridge framework:

```objc
@interface BearoundUnityBridge : NSObject
+ (instancetype)shared;
- (void)invokeWithSessionId:(NSString *)sessionId
                  requestId:(NSString *)requestId
                     action:(NSString *)action
                   argsJson:(NSString *)argsJson;
- (void)setSinkWithSessionId:(nullable NSString *)sessionId
                     handler:(nullable void (^)(NSString *sessionId, NSString *kind,
                                                NSString *requestId, NSString *name,
                                                NSString *json))handler;
+ (void)bootstrapWithLaunchOptions:(nullable NSDictionary *)launchOptions;
+ (BOOL)handleBackgroundSession:(NSString *)identifier completion:(void (^)(void))completion;
+ (void)logLaunchStep:(NSString *)step;
@end
```

The strings handed to the C callback are only valid during the call. The receiver copies them.

## Messages

The sink receives `(sessionId, kind, requestId, name, json)`.

| kind | requestId | name | json |
| --- | --- | --- | --- |
| `response` | the id of the request | the action | response envelope |
| `event` | empty string | the event name | event payload (an object) |

Response envelope:

```json
{ "ok": true, "result": { "status": "accepted" } }
{ "ok": false, "error": { "code": "INVALID_ARGUMENT", "message": "Business token is required" } }
```

`status` is `accepted` when the command was handed to the native SDK and `reached` when the
result describes a state that already holds. A `startScanning` that was accepted does not mean
detection is running: a start failure arrives later as an `error` event.

Error codes: `INVALID_ARGUMENT`, `UNKNOWN_ACTION`, `PROTOCOL_MISMATCH`, `NATIVE_ERROR`.

## Rules

1. Every request gets exactly one response, success or error.
2. A session is the lifetime of one C# runtime. `setSink(sessionId, callback)` starts it and
   replaces any previous sink. `setSink(null, null)` ends it.
3. A response is delivered only to the session that sent the request. A response for a session
   that is no longer connected is dropped.
4. Events carry the id of the session that is connected when they are delivered.
5. While no sink is connected the bridge keeps the last 50 events in memory, oldest dropped
   first. On `setSink` they are delivered before any newer event, in order.
6. Buffered and live messages go through one serial queue, so order is preserved.
7. `invoke` and `setSink` return immediately and may be called from any thread. The sink is
   called on a thread owned by the bridge, never on the caller's thread. The receiver hops to
   its own thread.
8. `setSink(null, null)` returns only after any in-flight sink call has finished. After it
   returns the old callback is never called again.
9. The bridge never throws into the caller and never lets an exception escape a callback.

## Actions

### handshake

Args: `{ "protocolVersion": 1 }`

Result:

```json
{ "status": "reached", "protocolVersion": 1, "bridgeVersion": "0.1.0",
  "nativeSdkVersion": "3.18.1", "platform": "android" }
```

Error `PROTOCOL_MISMATCH` when the requested version is not supported.

### configure

Args (only `businessToken` is required; an absent key means the native default):

| key | type | default |
| --- | --- | --- |
| `businessToken` | string | required |
| `scanPrecision` | `high`, `medium`, `low` | `high` |
| `maxQueuedPayloads` | number | 100 |
| `periodicReconciliationEnabled` | bool | true |
| `periodicReconciliationIntervalMs` | number | 1200000 |
| `periodicScanDurationMs` | number | 12000 |
| `presenceHeartbeatIntervalMs` | number | 300000 |
| `collectAdvertisingId` | bool | true |
| `collectLocation` | bool | true |
| `collectWifi` | bool | true |
| `adaptiveSamplingEnabled` | bool | true |
| `collectMotionSensors` | bool or null | null (follows location and Wi-Fi) |

Result: `{ "status": "accepted" }`. Error `INVALID_ARGUMENT` when the token is empty.

Calling `configure` again with the same values while detection is running does not restart
detection.

### startScanning, stopScanning

Args: `{}`. Result: `{ "status": "accepted" }`.

### isScanning

Args: `{}`. Result: `{ "status": "reached", "isScanning": true }`.

### requestForegroundPermissions, checkPermissions

Answered by the iOS bridge. Android resolves both in C# with `UnityEngine.Android.Permission` and never sends them
over the channel. `checkPermissions` responds with the current state and shows no dialog.

`requestForegroundPermissions` asks for location "While Using the App" when the status is undetermined and responds
when the status is decided. It responds with the current state, without waiting, when there is nothing to ask (status
already decided, or location services off). A pending request also responds with the state at that moment when the
app returns to the foreground after going to the background, and 300 s after it started. Requests that arrive while
one is waiting for the answer join that wait and receive the same result, read once when the wait ends. A wait
belongs to one session. Each request is checked against the connected session when it is handled: one from a session
that is no longer connected asks for nothing and gets no response, and a session change releases the waiting requests
of the session that left.

Args: `{}`.

Result:

```json
{ "status": "reached", "canScan": true, "bluetooth": true, "bluetoothAdvertise": true,
  "location": true, "nearbyWifiDevices": true, "notifications": true }
```

All six keys are booleans. `canScan` tells whether beacon detection can start. A missing key reads as `false`, which
is what the Editor stub answers.

On iOS: `location` is true for "While Using" or "Always"; `bluetooth` and `bluetoothAdvertise` are true when Bluetooth
is allowed; `nearbyWifiDevices` is always true; `notifications` reflects the current notification setting, is never
requested, and is `false` when the setting is not read within 2 s. `canScan` is the native SDK's detection readiness
being anything but `blind`: Bluetooth neither denied nor restricted, or location authorized with location services
on and Precise Location on. These actions never ask for Bluetooth: the native SDK creates its central manager when
it is first used, at launch, and that is when iOS shows the Bluetooth alert.

On Android (C# side): `canScan` is `BLUETOOTH_SCAN` on API 31 and newer, `ACCESS_FINE_LOCATION` on API 29 and 30,
and fine or coarse location on API 28 and older. When precise location is missing on API 31 and newer, fine and
coarse go in the same request. A request whose results never come back completes with the current state after
300 s.

## Events

| name | payload |
| --- | --- |
| `scanning` | `{ "isScanning": bool }` |
| `error` | `{ "message": string }` |
| `beacons` | `{ "beacons": [Beacon] }` |
| `syncLifecycle` | `{ "type": "started" or "completed", "beaconCount": number, "success"?: bool, "error"?: string }` |
| `backgroundDetection` | `{ "beaconCount": number }` |
| `beaconRegion` | `{ "type": "enter" or "exit" }` |
| `activeScan` | `{ "isActive": bool }` |
| `bluetoothZone` | iOS Bluetooth-only zone change, `{ "type": "enter" or "exit" }` |
| `bluetoothMode` | iOS Bluetooth-only scan mode, `{ "isActive": bool, "nextScanMs": number }`. Next idle scan time is Unix milliseconds, or `0` when absent. |
| `bluetoothState` | platform specific |

`Beacon`, always present: `uuid`, `major`, `minor`, `rssi`, `proximity`, `accuracy`, `timestamp`
(epoch milliseconds, 64 bit), `alreadySynced`. Optional on both platforms: `metadata`, `txPower`,
`syncedAt`. Android only: `isStale`, `rssiRaw`, `rssiSamples`. iOS only: `discoverySources` (an
array of strings). A field a platform does not have is omitted, never filled with a placeholder.
A non finite number is never written: `accuracy` falls back to `-1` and the sample statistics
to `0`.

## Launch log

Both bridges write one line per launch step with the tag `BearoundUnity`, in the form
`launch <step> uptimeMs=<n> thread=<main|other>`. Steps, in the order they are expected:

Android: `provider_created`, `sdk_first_access`, `listener_set`, `sink_attached`.

iOS: `native_layer_loaded`, `will_finish_launching`, `bootstrap_enter`, `bg_tasks_registered` (with `registered=<bool>`), `sdk_first_access`,
`sdk_delegate_set`, `sdk_background_tasks_armed`, `bootstrap_exit`, `did_finish_launching`,
`sink_attached`.

The C# side adds `unity_runtime_started` when the runtime initializes.
