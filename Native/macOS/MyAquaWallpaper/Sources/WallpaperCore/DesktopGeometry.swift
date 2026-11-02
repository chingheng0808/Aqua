import Foundation

public struct DesktopPoint: Equatable, Codable, Sendable {
    public var x: Double
    public var y: Double
    public init(x: Double, y: Double) { self.x = x; self.y = y }
}

/// 公開事件座標：螢幕本地 point，原點左上；timestamp 為開機後的單調秒數。
public struct DesktopClick: Equatable, Codable, Sendable {
    public let screenId: String
    public let x: Double
    public let y: Double
    public let timestamp: Double
    public init(screenId: String, x: Double, y: Double, timestamp: Double) {
        self.screenId = screenId; self.x = x; self.y = y; self.timestamp = timestamp
    }
}

public struct DesktopScreen: Equatable, Sendable {
    public let id: String
    public let x: Double
    public let y: Double
    public let width: Double
    public let height: Double
    public let scale: Double

    public init(id: String, x: Double, y: Double, width: Double, height: Double, scale: Double) {
        self.id = id; self.x = x; self.y = y; self.width = width; self.height = height; self.scale = scale
    }

    /// Quartz 全域左上座標轉成每屏本地 point；不可把不同螢幕套用同一個 Retina 倍率。
    public func localPoint(quartz: DesktopPoint, primaryTop: Double) -> DesktopPoint? {
        guard quartz.x.isFinite, quartz.y.isFinite, primaryTop.isFinite,
              width > 0, height > 0, scale.isFinite, scale > 0 else { return nil }
        let appKitY = primaryTop - quartz.y
        guard quartz.x >= x, quartz.x < x + width, appKitY > y, appKitY <= y + height else { return nil }
        return DesktopPoint(x: quartz.x - x, y: y + height - appKitY)
    }

    public func drawablePoint(local: DesktopPoint) -> DesktopPoint {
        DesktopPoint(x: local.x * scale, y: local.y * scale)
    }
}

/// 左鍵按下／放開判斷；dragged 只取消狀態，不接受或保存拖曳座標。
public struct DesktopClickRecognizer: Sendable {
    private var down: DesktopClick?
    public var maxDuration: Double = 0.4
    public var maxDistance: Double = 4
    public init() {}

    public mutating func press(_ click: DesktopClick, clickCount: Int) {
        down = clickCount == 1 && click.timestamp.isFinite && click.x.isFinite && click.y.isFinite ? click : nil
    }

    public mutating func release(_ click: DesktopClick, clickCount: Int) -> DesktopClick? {
        defer { down = nil }
        guard let start = down, clickCount == 1, start.screenId == click.screenId,
              click.timestamp.isFinite, click.x.isFinite, click.y.isFinite else { return nil }
        let duration = click.timestamp - start.timestamp
        let distance = hypot(click.x - start.x, click.y - start.y)
        guard duration >= 0, duration <= maxDuration, distance <= maxDistance else { return nil }
        return start
    }

    public mutating func reset() { down = nil }
    public mutating func dragged() { down = nil }
}

/// 延後到系統雙擊間隔後確認；新的按下、拖曳或停止來源均可取消，固定一個待確認槽。
public struct DesktopSingleClickConfirmation {
    private var pending: DesktopClick?
    private var deadline: Double = 0
    public init() {}

    public mutating func arm(_ click: DesktopClick, releasedAt: Double, interval: Double) -> Bool {
        cancel()
        guard releasedAt.isFinite, interval.isFinite, interval > 0, click.timestamp.isFinite,
              click.x.isFinite, click.y.isFinite, releasedAt >= click.timestamp,
              (releasedAt + interval).isFinite else { return false }
        pending = click
        deadline = releasedAt + interval
        return true
    }

    public mutating func take(at time: Double) -> DesktopClick? {
        guard time.isFinite, time >= deadline, let pending else { return nil }
        cancel()
        return pending
    }

    public mutating func cancel() { pending = nil; deadline = 0 }
}
