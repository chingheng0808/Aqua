import AppKit
import CoreGraphics

// 診斷只能把明確 true 當作鎖定；缺少非公開欄位時回報 unknown，不能預設為 true。
let session = CGSessionCopyCurrentDictionary() as? [String: Any]
let lock = session?["CGSSessionScreenIsLocked"] as? Bool
let state = lock.map { $0 ? "locked" : "unlocked" } ?? "unknown"
let screens: [[String: Any]] = NSScreen.screens.map { screen in
    let id = (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0
    return ["id": id, "asleep": CGDisplayIsAsleep(id) != 0,
            "active": CGDisplayIsActive(id) != 0, "online": CGDisplayIsOnline(id) != 0]
}
var result: [String: Any] = ["lockState": state, "screens": screens,
    "note": "Lock flag is undocumented; missing means unknown. Use actual renderer frames and pause reasons for performance validity."]
if let onConsole = session?[kCGSessionOnConsoleKey] as? Bool { result["onConsole"] = onConsole }
let data = try JSONSerialization.data(withJSONObject: result, options: [.sortedKeys])
print(String(decoding: data, as: UTF8.self))
