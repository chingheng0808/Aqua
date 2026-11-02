import AppKit
import Darwin
import WallpaperCore

/// 來源 PID 由 socket 的 LOCAL_PEERPID 取得，不信任訊息自報 PID 或可執行檔。
final class MainApplicationLink {
    private(set) var hint: MainApplicationHint?
    private var exitSource: DispatchSourceProcess?
    private let didExit: () -> Void

    init(hint: MainApplicationHint?, didExit: @escaping () -> Void) {
        self.didExit = didExit
        update(hint)
    }

    static func capture(pid: Int32, projectPath: String?, active: Bool) -> MainApplicationHint? {
        guard let app = NSRunningApplication(processIdentifier: pid), !app.isTerminated,
              let bundle = app.bundleURL, bundle.pathExtension == "app", let started = startTime(pid) else { return nil }
        var project: String?
        if let path = projectPath, path.utf8.count <= 4096, path.hasPrefix("/") {
            let candidate = URL(fileURLWithPath: path).standardizedFileURL
            if FileManager.default.fileExists(atPath: candidate.appendingPathComponent("ProjectSettings/ProjectVersion.txt").path) { project = candidate.path }
        }
        return MainApplicationHint(pid: pid, launchedAt: started, bundlePath: bundle.path,
                                   projectPath: project, hadAudioLease: active)
    }

    var sameApplicationRunning: Bool {
        guard let hint, let app = NSRunningApplication(processIdentifier: hint.pid), !app.isTerminated,
              let started = Self.startTime(hint.pid) else { return false }
        return started == hint.launchedAt && app.bundleURL?.path == hint.bundlePath
    }

    private static func startTime(_ pid: Int32) -> Double? {
        // 直接啟動的 Unity／Player 可能沒有 NSRunningApplication.launchDate；改用 kernel 啟動時間。
        var info = proc_bsdinfo()
        let size = Int32(MemoryLayout<proc_bsdinfo>.size)
        guard proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &info, size) == size, info.pbi_start_tvsec > 0 else { return nil }
        return Double(info.pbi_start_tvsec) + Double(info.pbi_start_tvusec) / 1_000_000
    }

    func update(_ next: MainApplicationHint?) {
        let same = hint?.pid == next?.pid && hint?.launchedAt == next?.launchedAt
        hint = next
        if same && exitSource != nil { return }
        exitSource?.cancel()
        exitSource = nil
        guard let next, sameApplicationRunning else { return }
        let source = DispatchSource.makeProcessSource(identifier: next.pid, eventMask: .exit, queue: .main)
        source.setEventHandler { [weak self] in
            guard let self, self.hint?.pid == next.pid, self.hint?.launchedAt == next.launchedAt else { return }
            self.exitSource?.cancel()
            self.exitSource = nil
            self.didExit()
        }
        exitSource = source
        source.resume()
    }

    var canOpen: Bool { hint.map { FileManager.default.fileExists(atPath: $0.bundlePath) } ?? false }

    func open(completion: @escaping (Error?) -> Void) {
        guard let hint else { completion(SceneError.invalid("主程式位置未知")); return }
        if sameApplicationRunning, let app = NSRunningApplication(processIdentifier: hint.pid) {
            app.activate(options: [.activateAllWindows])
            completion(nil)
            return
        }
        let config = NSWorkspace.OpenConfiguration()
        if let project = hint.projectPath { config.arguments = ["-projectPath", project] }
        NSWorkspace.shared.openApplication(at: URL(fileURLWithPath: hint.bundlePath), configuration: config) { _, error in completion(error) }
    }

    deinit { exitSource?.cancel() }
}
