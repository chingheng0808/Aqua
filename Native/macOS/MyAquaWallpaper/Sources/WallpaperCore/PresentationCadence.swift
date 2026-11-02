import Foundation

/// 顯示器時間戳允許 1 ms 抖動，但以固定相位限制長期幀數，不以遲到幀追趕。
public struct PresentationCadence {
    private var next: Double?
    private var last: Double?
    private var rate = 0
    public init() {}

    public mutating func begin(at timestamp: Double, fps: Int) -> Bool {
        guard timestamp.isFinite, timestamp >= 0, [15, 24, 30, 60].contains(fps),
              last == nil || timestamp > last! else { return false }
        let interval = 1 / Double(fps)
        let tolerance = min(0.001, interval * 0.05)
        if rate != fps { next = nil; rate = fps }
        if let last, timestamp - last < interval - tolerance { return false }
        if let next, timestamp + tolerance < next { return false }
        if let next, timestamp - next < interval {
            self.next = next + interval
        } else {
            next = timestamp + interval
        }
        last = timestamp
        return true
    }
}
