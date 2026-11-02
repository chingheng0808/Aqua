import Foundation

public struct TapLimiter {
    private var lastAccepted: Double?
    private var lastSeen: Double?
    private var heat: Double = 0
    public init() {}

    public mutating func accept(at time: Double) -> Float? {
        guard time.isFinite, lastSeen == nil || time >= lastSeen! else { return nil }
        if let lastSeen { heat = max(0, heat - (time - lastSeen) * 1.8) }
        lastSeen = time
        if let lastAccepted, time - lastAccepted < 0.25 {
            heat = min(12, heat + 0.1)
            return nil
        }
        lastAccepted = time
        heat = min(12, heat + 1)
        return Float(max(0.15, 1 / (1 + max(0, heat - 1) * 0.4)))
    }
}

/// 固定八槽位，資料格式直接對應 Metal float4；不配置每次敲擊的物件。
public struct TapEffectPool {
    public private(set) var entries = [SIMD4<Float>](repeating: SIMD4(0, 0, -1_000_000, 0), count: 8)
    public private(set) var expiry: Float = -1
    private var next = 0
    public init() {}

    public mutating func insert(x: Float, y: Float, time: Float, strength: Float) {
        guard x.isFinite, y.isFinite, time.isFinite, strength.isFinite,
              (0...1).contains(x), (0...1).contains(y), time >= 0, strength > 0 else { return }
        entries[next] = SIMD4(x, y, time, min(1, strength))
        next = (next + 1) % entries.count
        expiry = time + 2
    }

    public func isActive(at time: Float) -> Bool { time.isFinite && time >= 0 && time < expiry }
}
