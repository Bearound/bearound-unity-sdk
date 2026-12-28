// Development helpers for the proof app. These are not part of the Unity package.
import BearoundSDK
import Darwin
import UIKit

/// Returns the total native retry batch count, or -1 when unavailable.
@_cdecl("proof_retry_count")
public func proofRetryCount() -> Int32 {
    guard Thread.isMainThread else { return -1 }
    let count = BeAroundSDK.shared.pendingBatchCount
    guard count >= 0, count <= Int(Int32.max) else { return -1 }
    return Int32(count)
}

/// Returns a caller-owned CSV, or nil when the public SDK snapshot cannot describe every batch.
/// Call on the Unity main thread and release a nonnil result with proof_free_sizes.
@_cdecl("proof_retry_sizes")
public func proofRetrySizes() -> UnsafeMutablePointer<CChar>? {
    guard Thread.isMainThread else { return nil }
    let sdk = BeAroundSDK.shared
    let before = sdk.pendingBatchCount
    let batches = sdk.pendingBatches
    let after = sdk.pendingBatchCount
    // SDK 3.18.0 exposes legacy batches here, while pendingBatchCount also includes
    // observation envelopes. Report unavailable instead of presenting a partial queue.
    // Check both sides because the native sender can change storage during these reads.
    guard before == after, batches.count == after else { return nil }
    return strdup(batches.map { String($0.count) }.joined(separator: ","))
}

@_cdecl("proof_free_sizes")
public func proofFreeSizes(_ pointer: UnsafeMutableRawPointer?) {
    free(pointer)
}

/// Returns 1 for dark appearance, 0 for light appearance, or -1 off the main thread.
@_cdecl("proof_dark_mode")
public func proofDarkMode() -> Int32 {
    guard Thread.isMainThread else { return -1 }
    return UIScreen.main.traitCollection.userInterfaceStyle == .dark ? 1 : 0
}
