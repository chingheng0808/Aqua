import Foundation

/// 僅監看已送出但未完成的工作；暫停、沒有待辦或長時間排程中斷都重新給予恢復時間。
public struct GPUProgressWatchdog {
    private var lastCompleted: Int?
    private var lastObservation: Double?
    private var lastProgress: Double?
    private let timeout: Double
    public init(timeout: Double = 5) { self.timeout = timeout.isFinite && timeout > 0 ? timeout : 5 }

    public mutating func reset() { lastCompleted = nil; lastObservation = nil; lastProgress = nil }

    public mutating func isStalled(completed: Int, pending: Int, active: Bool, now: Double) -> Bool {
        guard active, pending > 0, completed >= 0, now.isFinite else { reset(); return false }
        if let previous = lastObservation, now < previous || now - previous > 2.5 { reset() }
        if lastCompleted == nil || completed != lastCompleted { lastProgress = now }
        lastCompleted = completed
        lastObservation = now
        return lastProgress.map { now - $0 >= timeout } ?? false
    }
}
