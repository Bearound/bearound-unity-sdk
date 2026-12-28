import Foundation
import CoreBluetooth
import UIKit
import UserNotifications
import BearoundSDK

/// Process-wide bridge between the Unity native layer and the BeAround SDK.
///
/// The Objective-C visible surface (`+shared`, `-invoke...`, `-setSink...`, `+bootstrap...`,
/// `+handleBackgroundSession...`, `+logLaunchStep:`) is the protocol described in
/// `Documentation~/protocol.md`. Every value crossing it is a UTF-8 string.
@objc(BearoundUnityBridge)
public final class BearoundUnityBridge: NSObject, BeAroundSDKDelegate {

  @objc(shared)
  public static let shared = BearoundUnityBridge()

  static let technology = "unity"
  static let protocolVersion = 1
  static let bridgeVersion = "0.1.0"
  private static let maxBufferedEvents = 50
  private static let configSignatureKey = "io.bearound.unity.configSignature"

  public typealias Sink = (String, String, String, String, String) -> Void

  private let invokeQueue = DispatchQueue(label: "io.bearound.unity.invoke")
  private let deliveryQueue = DispatchQueue(label: "io.bearound.unity.delivery")
  private let deliveryKey = DispatchSpecificKey<Bool>()

  /// Guards `sinkSession`, `sinkHandler` and `buffer`.
  private let lock = NSLock()
  private var sinkSession: String?
  private var sinkHandler: Sink?
  private var buffer: [(name: String, json: String)] = []

  private override init() {
    super.init()
    deliveryQueue.setSpecific(key: deliveryKey, value: true)
  }

  private var sdk: BeAroundSDK { BeAroundSDK.shared }

  // MARK: - Sink

  @objc(setSinkWithSessionId:handler:)
  public func setSink(sessionId: String?, handler: Sink?) {
    guard let sessionId = sessionId, let handler = handler else {
      lock.lock()
      sinkSession = nil
      sinkHandler = nil
      lock.unlock()
      // Decided on main at execution time: waiters of a session that is no longer current are dropped.
      DispatchQueue.main.async { self.dropStaleLocationWaiters() }
      // Returns only after any in-flight sink call finished (unless called from the sink).
      if DispatchQueue.getSpecific(key: deliveryKey) == nil { deliveryQueue.sync {} }
      return
    }
    lock.lock()
    let previousSession = sinkSession
    sinkSession = sessionId
    sinkHandler = handler
    let pending = buffer
    buffer.removeAll()
    // Enqueued while holding the lock so later live events queue behind the backlog.
    deliveryQueue.async { [self] in
      Self.logLaunchStep("sink_attached session=\(sessionId)")
      flush(pending)
    }
    lock.unlock()
    if previousSession != sessionId { DispatchQueue.main.async { self.dropStaleLocationWaiters() } }
  }

  private func flush(_ items: [(name: String, json: String)]) {
    for (index, item) in items.enumerated() {
      lock.lock()
      guard let session = sinkSession, let handler = sinkHandler else {
        // The sink went away mid-flush: keep the rest, in order, ahead of newer events.
        buffer.insert(contentsOf: items[index...], at: 0)
        trimBuffer()
        lock.unlock()
        return
      }
      lock.unlock()
      handler(session, "event", "", item.name, item.json)
    }
  }

  private func trimBuffer() {
    if buffer.count > Self.maxBufferedEvents {
      buffer.removeFirst(buffer.count - Self.maxBufferedEvents)
    }
  }

  func emit(_ name: String, _ payload: [String: Any]) {
    let json = Self.serialize(payload)
    lock.lock()
    if sinkHandler == nil {
      buffer.append((name, json))
      trimBuffer()
      lock.unlock()
      return
    }
    deliveryQueue.async { [self] in flush([(name, json)]) }
    lock.unlock()
  }

  private func respond(_ sessionId: String, _ requestId: String, _ action: String, _ envelope: [String: Any]) {
    let json = Self.serialize(envelope)
    deliveryQueue.async { [self] in
      lock.lock()
      let session = sinkSession
      let handler = sinkHandler
      lock.unlock()
      // A response only goes to the session that asked.
      guard let handler = handler, session == sessionId else { return }
      handler(sessionId, "response", requestId, action, json)
    }
  }

  // MARK: - Invoke

  @objc(invokeWithSessionId:requestId:action:argsJson:)
  public func invoke(sessionId: String, requestId: String, action: String, argsJson: String) {
    invokeQueue.async { [self] in
      // These two answer later (system dialog, notification settings), so they respond from
      // a completion instead of returning the envelope. The queue is never held waiting.
      if action == "checkPermissions" || action == "requestForegroundPermissions" {
        handlePermissions(sessionId, action, argsJson) { envelope in
          self.respond(sessionId, requestId, action, envelope)
        }
        return
      }
      let envelope = handle(action, argsJson)
      respond(sessionId, requestId, action, envelope)
    }
  }

  // MARK: - Permissions

  /// Waiters for the location request in flight, with the session that asked. Main thread only.
  private var locationWaiters: [(session: String, done: ([String: Any]) -> Void)] = []
  private var locationObservers: [NSObjectProtocol] = []
  private var locationPoll: Timer?
  private var locationDeadline: Timer?
  private var locationLeftForeground = false
  /// Bumped when a wait starts, so a delayed finish from an earlier wait is ignored.
  private var locationWaitGeneration = 0

  private func handlePermissions(_ sessionId: String, _ action: String, _ argsJson: String, _ done: @escaping ([String: Any]) -> Void) {
    guard let data = argsJson.data(using: .utf8),
      (try? JSONSerialization.jsonObject(with: data)) is [String: Any]
    else { return done(Self.failure("INVALID_ARGUMENT", "Arguments must be a JSON object")) }

    DispatchQueue.main.async { [self] in
      // A request from a session that was replaced while it sat in the queue does nothing:
      // its response would be dropped anyway.
      // The check is made when the request is handled here; a session replaced after that point
      // is cleaned up by dropStaleLocationWaiters.
      lock.lock()
      let current = sinkSession
      lock.unlock()
      guard current == sessionId else { return }
      if action == "requestForegroundPermissions", waitForLocationDecision(sessionId, done) { return }
      readPermissions(done)
    }
  }

  /// Reads the current state. Never prompts and never creates a CBCentralManager (that would
  /// raise the Bluetooth prompt); the class property is read instead.
  private func readPermissions(_ done: @escaping ([String: Any]) -> Void) {
    let status = BeAroundSDK.authorizationStatus()
    let location = status == .authorizedWhenInUse || status == .authorizedAlways
    let bluetooth = CBCentralManager.authorization == .allowedAlways
    // Same rule the SDK uses for its own readiness: location only counts with Precise Location
    // on, Bluetooth counts unless denied or restricted.
    let canScan = sdk.detectionReadiness != .blind
    // The settings read is asynchronous and can be slow to answer, so a short deadline
    // keeps the response from hanging: the first of the two answers wins.
    let gate = NSLock()
    var answered = false
    let finish: (Bool) -> Void = { notifications in
      gate.lock()
      let first = !answered
      answered = true
      gate.unlock()
      guard first else { return }
      done(Self.success([
        "status": "reached",
        "canScan": canScan,
        "bluetooth": bluetooth,
        "bluetoothAdvertise": bluetooth,
        "location": location,
        // iOS has no such permission.
        "nearbyWifiDevices": true,
        "notifications": notifications,
      ]))
    }
    UNUserNotificationCenter.current().getNotificationSettings { settings in
      finish(
        settings.authorizationStatus == .authorized
          || settings.authorizationStatus == .provisional
          || settings.authorizationStatus == .ephemeral)
    }
    DispatchQueue.global().asyncAfter(deadline: .now() + 2) { finish(false) }
  }

  /// Main thread. Returns false when there is nothing to wait for. Otherwise `done` is called with
  /// the state read once when the decision is known (or after a 5 minute safety deadline).
  /// Concurrent callers share one system request and one read.
  private func waitForLocationDecision(_ session: String, _ done: @escaping ([String: Any]) -> Void) -> Bool {
    guard BeAroundSDK.authorizationStatus() == .notDetermined else { return false }
    // With location services off the system raises no alert, so there is nothing to wait for.
    guard BeAroundSDK.isLocationAvailable() else { return false }
    // A wait belongs to one session: waiters of any other session are stale, so the new session
    // starts its own wait (own generation, deadline and foreground flag).
    if locationWaiters.contains(where: { $0.session != session }) {
      locationWaiters.removeAll { $0.session != session }
      tearDownLocationWait()
    }
    locationWaiters.append((session, done))
    guard locationWaiters.count == 1 else { return true }

    locationWaitGeneration += 1
    let generation = locationWaitGeneration
    locationLeftForeground = false
    let center = NotificationCenter.default
    locationObservers = [
      // Activation alone happens while the alert is still up; only a real trip to the
      // background followed by activation means the person came back.
      center.addObserver(forName: UIApplication.didEnterBackgroundNotification, object: nil, queue: .main) { [self] _ in
        locationLeftForeground = true
      },
      center.addObserver(forName: UIApplication.didBecomeActiveNotification, object: nil, queue: .main) { [self] _ in
        guard locationLeftForeground else { return }
        // The status can land just after the app becomes active.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
          if self.locationWaitGeneration == generation { self.finishLocationWait() }
        }
      },
    ]
    // The status change has no callback here, so it is checked on a light timer.
    locationPoll = Timer.scheduledTimer(withTimeInterval: 0.2, repeats: true) { [self] _ in
      if BeAroundSDK.authorizationStatus() != .notDetermined { finishLocationWait() }
    }
    // Safety net so the call can never hang (for example when the usage description is missing
    // and no alert is ever raised).
    locationDeadline = Timer.scheduledTimer(withTimeInterval: 300, repeats: false) { [self] _ in
      finishLocationWait()
    }
    sdk.requestLocationAuthorization(.whenInUse)
    return true
  }

  private func finishLocationWait() {
    guard !locationWaiters.isEmpty else { return }
    let waiters = locationWaiters
    locationWaiters = []
    tearDownLocationWait()
    // One read for everybody.
    readPermissions { envelope in waiters.forEach { $0.done(envelope) } }
  }

  /// Main thread, run at execution time against the current session, so a late call can never
  /// end the wait of the session that is current now.
  private func dropStaleLocationWaiters() {
    lock.lock()
    let current = sinkSession
    lock.unlock()
    locationWaiters.removeAll { $0.session != current }
    if locationWaiters.isEmpty { tearDownLocationWait() }
  }

  private func tearDownLocationWait() {
    locationLeftForeground = false
    locationObservers.forEach { NotificationCenter.default.removeObserver($0) }
    locationObservers = []
    locationPoll?.invalidate()
    locationPoll = nil
    locationDeadline?.invalidate()
    locationDeadline = nil
  }

  private func handle(_ action: String, _ argsJson: String) -> [String: Any] {
    switch action {
    case "handshake", "configure", "startScanning", "stopScanning", "isScanning": break
    default: return Self.failure("UNKNOWN_ACTION", "Unknown action: \(action)")
    }
    guard let data = argsJson.data(using: .utf8),
      let args = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    else { return Self.failure("INVALID_ARGUMENT", "Arguments must be a JSON object") }

    switch action {
    case "handshake":
      guard let requested = (args["protocolVersion"] as? NSNumber)?.intValue else {
        return Self.failure("INVALID_ARGUMENT", "protocolVersion is required")
      }
      guard requested == Self.protocolVersion else {
        return Self.failure("PROTOCOL_MISMATCH", "Unsupported protocol version \(requested)")
      }
      return Self.success([
        "status": "reached",
        "protocolVersion": Self.protocolVersion,
        "bridgeVersion": Self.bridgeVersion,
        "nativeSdkVersion": BeAroundSDK.version,
        "platform": "ios",
      ])
    case "configure":
      let token = (args["businessToken"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
      guard !token.isEmpty else { return Self.failure("INVALID_ARGUMENT", "Business token is required") }
      configure(token: token, args)
      return Self.success(["status": "accepted"])
    case "startScanning":
      DispatchQueue.main.async {
        self.sdk.delegate = self
        self.sdk.startScanning()
      }
      return Self.success(["status": "accepted"])
    case "stopScanning":
      DispatchQueue.main.async { self.sdk.stopScanning() }
      return Self.success(["status": "accepted"])
    default:
      return Self.success(["status": "reached", "isScanning": mainThreadSync { self.sdk.isScanning }])
    }
  }

  private func configure(token: String, _ config: [String: Any]) {
    let precision = mapScanPrecision(config["scanPrecision"] as? String ?? "high")
    let maxQueued = mapMaxQueuedPayloads(number(config["maxQueuedPayloads"], 100).intValue)
    // The wire carries milliseconds; the iOS SDK takes seconds. Validation and clamping
    // live in the native SDK.
    let reconciliationInterval = number(config["periodicReconciliationIntervalMs"], 20 * 60 * 1000).doubleValue / 1000.0
    let scanDuration = number(config["periodicScanDurationMs"], 12_000).doubleValue / 1000.0
    let heartbeat = number(config["presenceHeartbeatIntervalMs"], 5 * 60 * 1000).doubleValue / 1000.0

    let periodicEnabled = bool(config["periodicReconciliationEnabled"], true)
    let collectAdvertisingId = bool(config["collectAdvertisingId"], true)
    let collectLocation = bool(config["collectLocation"], true)
    let collectWifi = bool(config["collectWifi"], true)
    let adaptiveSampling = bool(config["adaptiveSamplingEnabled"], true)
    // Absent or null means "follow collectLocation / collectWifi", the SDK default.
    let collectMotionSensors = (config["collectMotionSensors"] as? NSNumber)?.boolValue

    // An app calls configure on every launch. When the SDK already scans with this exact
    // configuration (it restores itself when iOS relaunches the app), cycling the scan
    // would stop the scanner, flush an empty sync and cancel pending background tasks.
    // The scan is only cycled when something changed.
    let signature = Self.stableHash([
      token, precision.rawValue, String(maxQueued.rawValue), String(periodicEnabled),
      String(reconciliationInterval), String(scanDuration), String(heartbeat),
      String(collectAdvertisingId), String(collectLocation), String(collectWifi),
      String(adaptiveSampling), collectMotionSensors.map { String($0) } ?? "default",
    ].joined(separator: "|"))
    let unchanged = UserDefaults.standard.string(forKey: Self.configSignatureKey) == signature

    mainThreadSync {
      let restart = self.sdk.isScanning && !unchanged
      if restart { self.sdk.stopScanning() }

      self.sdk.configure(
        businessToken: token,
        scanPrecision: precision,
        maxQueuedPayloads: maxQueued,
        technology: Self.technology,
        periodicReconciliationEnabled: periodicEnabled,
        periodicReconciliationInterval: reconciliationInterval,
        periodicScanDuration: scanDuration,
        presenceHeartbeatInterval: heartbeat,
        collectAdvertisingId: collectAdvertisingId,
        collectLocation: collectLocation,
        collectWifi: collectWifi,
        adaptiveSamplingEnabled: adaptiveSampling,
        collectMotionSensors: collectMotionSensors
      )
      self.sdk.delegate = self
      UserDefaults.standard.set(signature, forKey: Self.configSignatureKey)

      if restart { self.sdk.startScanning() }
    }
  }

  /// FNV-1a. Stable across launches (Swift's own hashing is seeded per process) and keeps
  /// the business token out of the stored value.
  private static func stableHash(_ text: String) -> String {
    var hash: UInt64 = 0xcbf2_9ce4_8422_2325
    for byte in text.utf8 {
      hash ^= UInt64(byte)
      hash = hash &* 0x0000_0100_0000_01b3
    }
    return String(hash, radix: 16)
  }

  // MARK: - Launch

  private static var bootstrapped = false

  /// Launch wiring. Call it from `application:willFinishLaunchingWithOptions:`, on the main
  /// thread. Runs at most once per process and finishes all its work before returning.
  ///
  /// The order matters. When iOS relaunches the app in the background, creating the SDK
  /// singleton restores its saved configuration and schedules its background tasks, and
  /// BGTaskScheduler refuses to schedule while the tasks are not registered. So the tasks
  /// are registered first. The delegate is a runtime object and is never persisted, so it
  /// is set here, before any managed code runs.
  @objc(bootstrapWithLaunchOptions:)
  public static func bootstrap(launchOptions: [AnyHashable: Any]?) {
    if !Thread.isMainThread {
      DispatchQueue.main.sync { bootstrap(launchOptions: launchOptions) }
      return
    }
    guard !bootstrapped else { return }
    bootstrapped = true

    logLaunchStep("bootstrap_enter")

    BackgroundTaskManager.shared.registerTasks()
    logLaunchStep("bg_tasks_registered registered=\(BackgroundTaskManager.shared.tasksRegistered)")

    let started = DispatchTime.now().uptimeNanoseconds
    let sdk = BeAroundSDK.shared
    let tookMs = (DispatchTime.now().uptimeNanoseconds - started) / 1_000_000
    logLaunchStep("sdk_first_access tookMs=\(tookMs)")

    sdk.delegate = BearoundUnityBridge.shared
    logLaunchStep("sdk_delegate_set")

    // Automatic push handling also requires the host to opt into the SDK's
    // app delegate proxy. The default Unity export disables that proxy.
    sdk.registerBackgroundTasks()
    logLaunchStep("sdk_background_tasks_armed")

    logLaunchStep("bootstrap_exit")
  }

  /// Returns true when the background URL session belongs to the SDK (and the SDK now owns
  /// the completion handler), false when the host should handle it.
  @objc(handleBackgroundSession:completion:)
  public static func handleBackgroundSession(_ identifier: String, completion: @escaping () -> Void) -> Bool {
    guard identifier == BeAroundSDK.backgroundURLSessionIdentifier else { return false }
    BeAroundSDK.shared.handleBackgroundURLSessionEvents(identifier: identifier, completionHandler: completion)
    return true
  }

  /// Milliseconds since process start: the kernel start time read once through `sysctl`
  /// (`KERN_PROC_PID`, `kp_proc.p_starttime`). If the call fails, the time of the first
  /// log line is the reference.
  private static let processStart: Date = {
    var info = kinfo_proc()
    var size = MemoryLayout<kinfo_proc>.stride
    var mib: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_PID, getpid()]
    if sysctl(&mib, UInt32(mib.count), &info, &size, nil, 0) == 0 {
      let start = info.kp_proc.p_starttime
      return Date(timeIntervalSince1970: TimeInterval(start.tv_sec) + TimeInterval(start.tv_usec) / 1_000_000)
    }
    return Date()
  }()

  @objc(logLaunchStep:)
  public static func logLaunchStep(_ step: String) {
    let uptimeMs = Int(Date().timeIntervalSince(processStart) * 1000)
    let thread = Thread.isMainThread ? "main" : "other"
    NSLog("%@", "[BearoundUnity] launch \(step) uptimeMs=\(uptimeMs) thread=\(thread)")
  }

  // MARK: - BeAroundSDKDelegate

  public func didUpdateBeacons(_ beacons: [Beacon]) {
    emit("beacons", ["beacons": beacons.map { mapBeacon($0) }])
  }

  public func didFailWithError(_ error: Error) {
    emit("error", ["message": error.localizedDescription])
  }

  public func didChangeScanning(isScanning: Bool) {
    emit("scanning", ["isScanning": isScanning])
  }

  public func willStartSync(beaconCount: Int) {
    emit("syncLifecycle", ["type": "started", "beaconCount": beaconCount])
  }

  public func didCompleteSync(beaconCount: Int, success: Bool, error: Error?) {
    var payload: [String: Any] = ["type": "completed", "beaconCount": beaconCount, "success": success]
    if let error = error { payload["error"] = error.localizedDescription }
    emit("syncLifecycle", payload)
  }

  public func didDetectBeaconInBackground(beacons: [Beacon]) {
    emit("backgroundDetection", ["beaconCount": beacons.count])
  }

  public func didEnterBeaconRegion() {
    emit("beaconRegion", ["type": "enter"])
  }

  public func didExitBeaconRegion() {
    emit("beaconRegion", ["type": "exit"])
  }

  public func didEnterBluetoothZone() {
    emit("bluetoothZone", ["type": "enter"])
  }

  public func didExitBluetoothZone() {
    emit("bluetoothZone", ["type": "exit"])
  }

  public func didChangeBluetoothScanMode(_ mode: BluetoothScanMode, nextIdleScanAt: Date?) {
    emit("bluetoothMode", [
      "isActive": mode == .active,
      "nextScanMs": nextIdleScanAt.map { Int64($0.timeIntervalSince1970 * 1000) } ?? 0,
    ])
  }

  public func didChangeActiveScanState(isActive: Bool) {
    emit("activeScan", ["isActive": isActive])
  }

  // MARK: - Mapping

  private func mapBeacon(_ beacon: Beacon) -> [String: Any] {
    var payload: [String: Any] = [
      "uuid": beacon.uuid.uuidString,
      "major": beacon.major,
      "minor": beacon.minor,
      "rssi": beacon.rssi,
      "proximity": mapProximity(beacon.proximity),
      // NSJSONSerialization raises an Objective-C exception on NaN or infinity.
      "accuracy": beacon.accuracy.isFinite ? beacon.accuracy : -1,
      "timestamp": Int64(beacon.timestamp.timeIntervalSince1970 * 1000),
      "discoverySources": beacon.discoverySources.map { mapDiscoverySource($0) }.sorted(),
      "alreadySynced": beacon.alreadySynced,
    ]
    if let metadata = beacon.metadata { payload["metadata"] = mapMetadata(metadata) }
    if let txPower = beacon.txPower { payload["txPower"] = txPower }
    if let syncedAt = beacon.syncedAt { payload["syncedAt"] = Int64(syncedAt.timeIntervalSince1970 * 1000) }
    return payload
  }

  private func mapDiscoverySource(_ source: BeaconDiscoverySource) -> String {
    switch source {
    case .serviceUUID: return "serviceUUID"
    case .name: return "name"
    case .coreLocation: return "coreLocation"
    }
  }

  private func mapProximity(_ proximity: BeaconProximity) -> String {
    switch proximity {
    case .immediate: return "immediate"
    case .near: return "near"
    case .far: return "far"
    case .bt: return "bt"
    case .unknown: return "unknown"
    }
  }

  private func mapMetadata(_ metadata: BeaconMetadata) -> [String: Any] {
    var payload: [String: Any] = [
      "firmwareVersion": metadata.firmwareVersion,
      "batteryLevel": metadata.batteryLevel,
      "movements": metadata.movements,
      "temperature": metadata.temperature,
    ]
    if let txPower = metadata.txPower { payload["txPower"] = txPower }
    if let rssiFromBLE = metadata.rssiFromBLE { payload["rssiFromBLE"] = rssiFromBLE }
    if let isConnectable = metadata.isConnectable { payload["isConnectable"] = isConnectable }
    return payload
  }

  private func mapScanPrecision(_ value: String) -> ScanPrecision {
    switch value.lowercased() {
    case "medium": return .medium
    case "low": return .low
    default: return .high
    }
  }

  private func mapMaxQueuedPayloads(_ value: Int) -> MaxQueuedPayloads {
    switch value {
    case 50: return .small
    case 200: return .large
    case 500: return .xlarge
    default: return .medium
    }
  }

  private func number(_ value: Any?, _ fallback: Double) -> NSNumber {
    (value as? NSNumber) ?? NSNumber(value: fallback)
  }

  private func bool(_ value: Any?, _ fallback: Bool) -> Bool {
    (value as? NSNumber)?.boolValue ?? fallback
  }

  @discardableResult
  private func mainThreadSync<T>(_ work: () -> T) -> T {
    if Thread.isMainThread { return work() }
    var result: T!
    DispatchQueue.main.sync { result = work() }
    return result
  }

  // MARK: - JSON

  private static func success(_ result: [String: Any]) -> [String: Any] {
    ["ok": true, "result": result]
  }

  private static func failure(_ code: String, _ message: String) -> [String: Any] {
    ["ok": false, "error": ["code": code, "message": message]]
  }

  private static func serialize(_ object: [String: Any]) -> String {
    guard JSONSerialization.isValidJSONObject(object),
      let data = try? JSONSerialization.data(withJSONObject: object),
      let text = String(data: data, encoding: .utf8)
    else { return "{}" }
    return text
  }
}
