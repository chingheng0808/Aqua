import AppKit
import CoreGraphics
import WallpaperCore
import MetalKit

final class DesktopWindow: NSWindow {
    private(set) var renderer: AquariumRenderer?
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }

    init(screen: NSScreen, image: NSImage?, renderer: AquariumRenderer? = nil) {
        super.init(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopIconWindow)) - 1)
        ignoresMouseEvents = true
        acceptsMouseMovedEvents = false
        hasShadow = false
        isOpaque = true
        backgroundColor = NSColor(calibratedRed: 0.035, green: 0.12, blue: 0.16, alpha: 1)
        isReleasedWhenClosed = false
        isExcludedFromWindowsMenu = true
        animationBehavior = .none
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle]
        self.renderer = renderer
        if let renderer {
            let view = MTKView(frame: NSRect(origin: .zero, size: screen.frame.size), device: renderer.device)
            view.autoresizingMask = [.width, .height]
            contentView = view
            renderer.attach(to: view)
        } else if let image {
            let view = NSImageView(frame: NSRect(origin: .zero, size: screen.frame.size))
            view.image = image
            view.imageScaling = .scaleProportionallyUpOrDown
            view.autoresizingMask = [.width, .height]
            contentView = view
        } else {
            contentView = StaticPreviewView(frame: NSRect(origin: .zero, size: screen.frame.size))
        }
        setFrame(screen.frame, display: true)
        // 不啟用 app，不呼叫 makeKeyAndOrderFront；底下的原桌布完全不修改。
        orderFrontRegardless()
    }

    override func close() {
        renderer?.pause()
        renderer = nil
        super.close()
    }
}

/// 階段 1 的靜態辨識圖，沒有動畫 timer，也不代表最終水族箱場景。
private final class StaticPreviewView: NSView {
    override func draw(_ dirtyRect: NSRect) {
        NSGradient(starting: NSColor(calibratedRed: 0.06, green: 0.22, blue: 0.26, alpha: 1),
                   ending: NSColor(calibratedRed: 0.015, green: 0.055, blue: 0.08, alpha: 1))?.draw(in: bounds, angle: -90)
        let paragraph = NSMutableParagraphStyle()
        paragraph.alignment = .center
        let text = "MyAqua · 桌面平台層靜態預覽"
        (text as NSString).draw(in: NSRect(x: 20, y: bounds.midY - 15, width: bounds.width - 40, height: 40),
                               withAttributes: [.font: NSFont.systemFont(ofSize: 20, weight: .light),
                                                .foregroundColor: NSColor.white.withAlphaComponent(0.55),
                                                .paragraphStyle: paragraph])
    }
}

extension NSScreen {
    var displayID: CGDirectDisplayID {
        (deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0
    }

    var stableID: String {
        guard let uuid = CGDisplayCreateUUIDFromDisplayID(displayID)?.takeRetainedValue() else {
            return "display-\(displayID)"
        }
        return CFUUIDCreateString(nil, uuid) as String
    }

    var descriptor: DesktopScreen {
        DesktopScreen(id: stableID, x: frame.minX, y: frame.minY, width: frame.width,
                      height: frame.height, scale: backingScaleFactor)
    }
}
