import AppKit
import ApplicationServices
import WallpaperCore

protocol DesktopClickSource: AnyObject {
    var isRunning: Bool { get }
    func updateActiveScreens(_ ids: Set<String>)
    func start(onClick: @escaping (DesktopClick) -> Void) -> Bool
    func stop()
}

/// 被動觀察左鍵；拖曳只讀事件種類，不讀座標。不攔截、不重發、不記錄或上傳。
final class MacDesktopClickSource: DesktopClickSource {
    private var monitor: Any?
    private var recognizer = DesktopClickRecognizer()
    private var generation = 0
    private let hitQueue = DispatchQueue(label: "MyAqua.desktop-hit-test", qos: .utility)
    private var busy = false
    private var onClick: ((DesktopClick) -> Void)?
    private var downPoint: CGPoint?
    private var pendingPoints: (CGPoint, CGPoint)?
    private var confirmation = DesktopSingleClickConfirmation()
    private var confirmationTimer: DispatchSourceTimer?
    private var lastHitTest: Double = -.infinity
    private var inputGeneration = 0
    private var activeScreens = Set<String>()
    var isRunning: Bool { monitor != nil }

    func updateActiveScreens(_ ids: Set<String>) {
        guard ids != activeScreens else { return }
        activeScreens = ids
        recognizer.reset()
        downPoint = nil
        cancelPending()
    }

    func start(onClick: @escaping (DesktopClick) -> Void) -> Bool {
        stop()
        guard AXIsProcessTrusted() else { return false }
        self.onClick = onClick
        monitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .leftMouseUp, .leftMouseDragged]) { [weak self] event in
            self?.receive(event)
        }
        return monitor != nil
    }

    func stop() {
        generation += 1
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        recognizer.reset()
        downPoint = nil
        cancelPending()
        confirmationTimer?.cancel()
        confirmationTimer = nil
        onClick = nil
    }

    private func receive(_ event: NSEvent) {
        // 必須在 cgEvent／location／權限查詢之前返回，拖曳座標完全不讀取。
        if event.type == .leftMouseDragged {
            recognizer.dragged()
            downPoint = nil
            cancelPending()
            return
        }
        if event.type == .leftMouseDown { cancelPending() }
        guard AXIsProcessTrusted(), let point = event.cgEvent?.location else { stop(); return }
        let top = NSScreen.screens.first(where: { $0.displayID == CGMainDisplayID() })?.frame.maxY ?? 0
        let screens = NSScreen.screens.map(\.descriptor)
        let quartz = DesktopPoint(x: point.x, y: point.y)
        guard let screen = screens.first(where: { $0.localPoint(quartz: quartz, primaryTop: top) != nil }),
              activeScreens.contains(screen.id),
              let local = screen.localPoint(quartz: quartz, primaryTop: top) else { recognizer.reset(); downPoint = nil; return }
        let click = DesktopClick(screenId: screen.id, x: local.x, y: local.y, timestamp: event.timestamp)
        if event.type == .leftMouseDown {
            downPoint = event.clickCount == 1 ? point : nil
            recognizer.press(click, clickCount: event.clickCount)
            return
        }
        let startPoint = downPoint
        downPoint = nil
        guard let candidate = recognizer.release(click, clickCount: event.clickCount), let startPoint else { return }
        let interval = NSEvent.doubleClickInterval + 0.02
        guard confirmation.arm(candidate, releasedAt: click.timestamp, interval: interval) else { return }
        pendingPoints = (startPoint, point)
        if confirmationTimer == nil {
            let timer = DispatchSource.makeTimerSource(queue: .main)
            timer.setEventHandler { [weak self] in self?.confirmSingleClick() }
            confirmationTimer = timer
            timer.schedule(deadline: .now() + interval)
            timer.resume()
        } else { confirmationTimer?.schedule(deadline: .now() + interval) }
    }

    private func cancelPending() {
        inputGeneration &+= 1
        confirmation.cancel()
        let hadPending = pendingPoints != nil
        pendingPoints = nil
        if hadPending { confirmationTimer?.schedule(deadline: .distantFuture) }
    }

    private func confirmSingleClick() {
        confirmationTimer?.schedule(deadline: .distantFuture)
        guard let candidate = confirmation.take(at: ProcessInfo.processInfo.systemUptime),
              let (startPoint, point) = pendingPoints else { cancelPending(); return }
        pendingPoints = nil
        let now = ProcessInfo.processInfo.systemUptime
        guard activeScreens.contains(candidate.screenId), !busy, now - lastHitTest >= 0.25, AXIsProcessTrusted() else { return }
        lastHitTest = now
        // 只保留一個進行中的命中測試，AX 回應慢時丟棄，不累積工作也不阻塞主執行緒。
        busy = true
        let token = generation
        let inputToken = inputGeneration
        hitQueue.async { [weak self] in
            let blank = Self.isBlankFinderDesktop(startPoint) && Self.isBlankFinderDesktop(point)
            DispatchQueue.main.async {
                guard let self else { return }
                self.busy = false
                guard self.generation == token, self.inputGeneration == inputToken, blank, AXIsProcessTrusted() else { return }
                self.onClick?(candidate)
            }
        }
    }

    private static func isBlankFinderDesktop(_ point: CGPoint) -> Bool {
        guard let windows = CGWindowListCopyWindowInfo(.optionOnScreenOnly, kCGNullWindowID) as? [[String: Any]] else { return false }
        let finderPIDs = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.finder").map(\.processIdentifier)
        for window in windows {
            guard let pid = window[kCGWindowOwnerPID as String] as? Int32,
                  let bounds = window[kCGWindowBounds as String] as? [String: Any],
                  let rect = CGRect(dictionaryRepresentation: bounds as CFDictionary), rect.contains(point),
                  (window[kCGWindowAlpha as String] as? Double ?? 1) > 0 else { continue }
            // Finder 的一般視窗也不能觸發；不依視窗標題、檔名或螢幕截圖做辨識。
            guard finderPIDs.contains(pid),
                  (window[kCGWindowLayer as String] as? Int) == Int(CGWindowLevelForKey(.desktopIconWindow)) else { return false }
            let system = AXUIElementCreateSystemWide()
            AXUIElementSetMessagingTimeout(system, 0.15)
            var hit: AXUIElement?
            guard AXUIElementCopyElementAtPosition(system, Float(point.x), Float(point.y), &hit) == .success,
                  let hit else { return false }
            AXUIElementSetMessagingTimeout(hit, 0.15)
            var role: CFTypeRef?
            var hitPID: pid_t = 0
            guard AXUIElementGetPid(hit, &hitPID) == .success, hitPID == pid,
                  AXUIElementCopyAttributeValue(hit, kAXRoleAttribute as CFString, &role) == .success else { return false }
            // 採白名單，圖示／文字／未知角色全部忽略。不同 macOS Finder 行為需實機驗收。
            return role as? String == kAXScrollAreaRole
        }
        return false
    }

    deinit { stop() }
}
