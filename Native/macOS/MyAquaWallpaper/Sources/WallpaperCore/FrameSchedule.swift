import Foundation

/// 單調時鐘；不追趕遺失的幀，也不在恢復時重置上次開始時間。
public struct FrameSchedule {
    private var lastStart: UInt64?
    public init() {}
    public static func interval(fps: Int) -> UInt64 {
        1_000_000_000 / UInt64([15, 24, 30, 60].contains(fps) ? fps : 30)
    }
    public func deadline(now: UInt64, fps: Int, framesPerTick: Int = 1) -> UInt64 {
        guard let lastStart else { return now }
        let interval = Self.interval(fps: fps) * UInt64(framesPerTick == 2 ? 2 : 1)
        let (next, overflow) = lastStart.addingReportingOverflow(interval)
        return overflow ? UInt64.max : max(now, next)
    }
    public mutating func begin(at now: UInt64, fps: Int, framesPerTick: Int = 1) -> Bool {
        guard now >= deadline(now: now, fps: fps, framesPerTick: framesPerTick) else { return false }
        lastStart = now
        return true
    }
}

public struct EnergyInputs {
    public var systemPaused = false
    public var fullscreen = false
    public var occluded = false
    public var battery = false
    public var lowPower = false
    public var idleSeconds: Double = 0
    public init() {}
}

public enum EnergyPolicy {
    /// nil 表示完全暫停，呼叫端須取消排程、音訊與（全部螢幕暫停時）監聽。
    public static func fps(settings: WallpaperSettings, input: EnergyInputs) -> Int? {
        guard settings.enabled, !input.systemPaused,
              !(settings.pauseFullscreen && input.fullscreen), !(settings.pauseOccluded && input.occluded) else { return nil }
        let reduce = (settings.reduceOnBattery && (input.battery || input.lowPower)) ||
            (settings.reduceWhenIdle && input.idleSeconds.isFinite && input.idleSeconds >= 120)
        return reduce ? min(15, settings.fps) : settings.fps
    }
}

public struct AdaptiveQuality {
    public private(set) var tier = "medium"
    private var nextChange: Double = 0
    public init() {}
    public mutating func observe(gpuMilliseconds: Double, fps: Int, now: Double) -> String? {
        guard gpuMilliseconds.isFinite, gpuMilliseconds > 0, now.isFinite, now >= nextChange, fps > 0 else { return nil }
        let budget = 1000 / Double(fps) * 0.035
        let levels = ["low", "medium", "high"]
        let index = levels.firstIndex(of: tier) ?? 1
        let target = gpuMilliseconds > budget ? max(0, index-1) : gpuMilliseconds < budget*0.35 ? min(2, index+1) : index
        guard target != index else { return nil }
        tier = levels[target]
        nextChange = now + 30
        return tier
    }
}
