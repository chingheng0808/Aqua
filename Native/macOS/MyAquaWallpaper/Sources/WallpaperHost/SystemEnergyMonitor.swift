import AppKit
import IOKit.ps
import WallpaperCore

/// 只讀電源與合併的閒置秒數；不訂閱鍵盤或滑鼠移動事件。
final class SystemEnergyMonitor {
    private var powerSource: CFRunLoopSource?
    private var observer: NSObjectProtocol?
    private let changed: () -> Void

    init(changed: @escaping () -> Void) {
        self.changed = changed
        powerSource = IOPSNotificationCreateRunLoopSource({ context in
            guard let context else { return }
            Unmanaged<SystemEnergyMonitor>.fromOpaque(context).takeUnretainedValue().changed()
        }, Unmanaged.passUnretained(self).toOpaque())?.takeRetainedValue()
        if let powerSource { CFRunLoopAddSource(CFRunLoopGetMain(), powerSource, .commonModes) }
        observer = NotificationCenter.default.addObserver(forName: .NSProcessInfoPowerStateDidChange, object: nil,
            queue: .main) { [weak self] _ in self?.changed() }
    }

    func sample() -> EnergyInputs {
        var input = EnergyInputs()
        if let info = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
           let source = IOPSGetProvidingPowerSourceType(info)?.takeUnretainedValue() {
            input.battery = source as String == kIOPSBatteryPowerValue
        }
        input.lowPower = ProcessInfo.processInfo.isLowPowerModeEnabled
        input.idleSeconds = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: CGEventType(rawValue: UInt32.max)!)
        return input
    }

    deinit {
        if let observer { NotificationCenter.default.removeObserver(observer) }
        if let powerSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), powerSource, .commonModes)
            CFRunLoopSourceInvalidate(powerSource)
        }
    }
}
