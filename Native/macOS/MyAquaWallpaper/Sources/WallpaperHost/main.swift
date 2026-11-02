import AppKit
import WallpaperCore
import Darwin

struct Options {
    var screens = "main"
    var image: NSImage?
    var exitAfter: Double?
    var selfTest = false
    var sceneDirectory: URL?
    var renderPreview: URL?
    var previewTime: Float = 0
    var fps = 30
    var quality = "medium"
    var benchmark1080p = false
    var staticPreview = false
    var audioSelfTest = false
    var audioOffline = false
    var tapPreview = false
    var tapAudioSelfTest = false
    var displayLinkExperiment = false
    var waitForState = false
    var framesPerSubmission = 2
    var stateDirectory = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("MyAqua/Wallpaper", isDirectory: true)

    init(_ arguments: [String]) throws {
        var i = 0
        while i < arguments.count {
            let flag = arguments[i]
            if flag == "--self-test" { selfTest = true; exitAfter = 1; i += 1; continue }
            if flag == "--benchmark-1080p" { benchmark1080p = true; i += 1; continue }
            if flag == "--static-preview" { staticPreview = true; i += 1; continue }
            if flag == "--audio-self-test" { audioSelfTest = true; i += 1; continue }
            if flag == "--audio-offline-validation" { audioOffline = true; i += 1; continue }
            if flag == "--tap-preview" { tapPreview = true; i += 1; continue }
            if flag == "--tap-audio-self-test" { tapAudioSelfTest = true; i += 1; continue }
            if flag == "--display-link-experiment" { displayLinkExperiment = true; framesPerSubmission = 1; i += 1; continue }
            if flag == "--wait-for-state" { waitForState = true; i += 1; continue }
            if flag == "--frame-batch-experiment" { framesPerSubmission = 2; displayLinkExperiment = false; i += 1; continue }
            if flag == "--single-frame-submission" { framesPerSubmission = 1; displayLinkExperiment = false; i += 1; continue }
            guard i + 1 < arguments.count else { throw NSError(domain: "缺少參數值", code: 2) }
            let value = arguments[i + 1]
            switch flag {
            case "--scene": sceneDirectory = URL(fileURLWithPath: value, isDirectory: true)
            case "--render-preview": renderPreview = URL(fileURLWithPath: value)
            case "--preview-time":
                guard let time = Float(value), time.isFinite, time >= 0 else { throw SceneError.invalid("預覽時間") }
                previewTime = time
            case "--fps":
                guard let rate = Int(value), [15, 24, 30, 60].contains(rate) else { throw SceneError.invalid("FPS") }
                fps = rate
            case "--quality":
                guard ["low", "medium", "high", "auto"].contains(value) else { throw SceneError.invalid("畫質") }
                quality = value
            case "--screens": screens = value
            case "--image":
                guard let loaded = NSImage(contentsOfFile: value) else { throw NSError(domain: "無法讀取靜態圖片", code: 2) }
                image = loaded
            case "--exit-after":
                guard let seconds = Double(value), seconds.isFinite, seconds > 0 else { throw NSError(domain: "退出秒數不合法", code: 2) }
                exitAfter = seconds
            case "--state-directory": stateDirectory = URL(fileURLWithPath: value, isDirectory: true)
            default: throw NSError(domain: "未知參數：\(flag)", code: 2)
            }
            i += 2
        }
    }
}

final class WallpaperDelegate: NSObject, NSApplicationDelegate {
    private let options: Options
    private var instanceLock: SingleInstanceLock?
    private var windows: [DesktopWindow] = []
    private var statusItem: NSStatusItem?
    private let clickSource = MacDesktopClickSource()
    private var diagnosticEnabled = false
    private var diagnosticCount = 0
    private var tapAudio: TapAudio?
    private var tapStartFailed = false
    private var awaitingState = false
    private var startupTimer: DispatchSourceTimer?
    private var tapStatus: String {
        if !persisted.settings.enabled || !persisted.settings.tapEnabled { return "off" }
        if !AXIsProcessTrusted() { return "permissionRequired" }
        if renderingScreens.isEmpty { return "paused" }
        return clickSource.isRunning ? "listening" : "monitorUnavailable"
    }
    private var workspaceObservers: [NSObjectProtocol] = []
    private var screenObserver: NSObjectProtocol?
    private var lockObservers: [NSObjectProtocol] = []
    private var exitTimer: Timer?
    private var signalSources: [DispatchSourceSignal] = []
    private var suspensionReasons = Set<String>()
    private var ipc: WallpaperIPCServer?
    private var persisted = PersistedWallpaper()
    private var activeScene: URL?
    private var audio: AmbientAudio?
    private var audioStartFailed = false
    private var mainActive = false
    private var mainClient: String?
    private var mainApplication: MainApplicationLink?
    private var pauseItem: NSMenuItem?
    private var openItem: NSMenuItem?
    private var energyMonitor: SystemEnergyMonitor?
    private var energyTimer: DispatchSourceTimer?
    private var occlusionObserver: NSObjectProtocol?
    private var renderingScreens = Set<String>()
    private var rebuilding = false
    private var refreshingEnergy = false
    private var autoQuality = AdaptiveQuality()
    private var terminating = false
    private var usesSavedSettings: Bool { options.sceneDirectory == nil && options.image == nil && !options.selfTest && !options.staticPreview }
    private var stateURL: URL { options.stateDirectory.appendingPathComponent("helper-state.json") }

    init(options: Options) { self.options = options }

    func applicationDidFinishLaunching(_ notification: Notification) {
        do { instanceLock = try SingleInstanceLock(directory: options.stateDirectory) }
        catch SingleInstanceLock.Failure.alreadyRunning { print("MyAquaWallpaper 已在執行"); NSApp.terminate(nil); return }
        catch { fputs("無法取得桌面程式鎖：\(error)\n", stderr); Darwin.exit(1) }
        activeScene = options.sceneDirectory
        if let session = CGSessionCopyCurrentDictionary() as? [String: Any] {
            if session[kCGSessionOnConsoleKey] as? Bool != true { suspensionReasons.insert("session") }
            // 此鎖定 key 與 distributed 通知不是 Apple 公開承諾的介面，需各版 macOS 實機驗收。
            if session["CGSSessionScreenIsLocked"] as? Bool == true { suspensionReasons.insert("lock") }
        } else { suspensionReasons.insert("session") }
        if !NSScreen.screens.isEmpty && NSScreen.screens.allSatisfy({ CGDisplayIsAsleep($0.displayID) != 0 }) {
            suspensionReasons.insert("display")
        }
        if usesSavedSettings {
            do {
                if FileManager.default.fileExists(atPath: stateURL.path) {
                    persisted = try JSONDecoder().decode(PersistedWallpaper.self, from: Data(contentsOf: stateURL))
                    if let id = persisted.snapshot { activeScene = try SnapshotLocation.resolve(id, directory: options.stateDirectory) }
                }
            } catch { persisted = PersistedWallpaper(); activeScene = nil; fputs("桌面設定讀取失敗，使用停用預設值：\(error)\n", stderr) }
        }
        mainApplication = MainApplicationLink(hint: persisted.mainApplication) { [weak self] in self?.releaseMainAudio() }
        mainActive = persisted.mainApplication?.hadAudioLease == true && mainApplication?.sameApplicationRunning == true
        awaitingState = usesSavedSettings && options.waitForState
        if awaitingState {
            suspensionReasons.insert("startup")
            let timer = DispatchSource.makeTimerSource(queue: .main)
            timer.schedule(deadline: .now() + 10)
            timer.setEventHandler { [weak self] in
                guard self?.awaitingState == true else { return }
                NSApp.terminate(nil)
            }
            startupTimer = timer
            timer.resume()
        }
        rebuildWindows()
        updateAudio()
        buildMenu()
        energyMonitor = SystemEnergyMonitor { [weak self] in self?.refreshEnergy() }
        occlusionObserver = NotificationCenter.default.addObserver(forName: NSWindow.didChangeOcclusionStateNotification,
            object: nil, queue: .main) { [weak self] notification in
                if notification.object is DesktopWindow { self?.refreshEnergy() }
            }
        if !options.selfTest {
            do {
                ipc = try WallpaperIPCServer(directory: options.stateDirectory, disconnected: { [weak self] id in
                    guard let self, self.mainClient == id else { return }
                    self.releaseMainAudio()
                }, audioStatus: { [weak self] in self?.audio?.status ?? IPCAudioStatus(running: false, decodeCount: 0, players: 0) },
                   currentSettings: { [weak self] in self?.persisted.settings },
                   tapStatus: { [weak self] in self?.tapStatus }) { [weak self] envelope, client, pid, duplicate, completion in
                    guard let self else { completion("stopping"); return }
                    self.applyIPC(envelope, client: client, pid: pid, duplicate: duplicate, completion: completion)
                }
            } catch { fputs("IPC 啟動失敗：\(error)\n", stderr); NSApp.terminate(nil); return }
        }
        screenObserver = NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification,
                                                               object: nil, queue: .main) { [weak self] _ in self?.rebuildWindows() }
        let workspace = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.didActivateApplicationNotification, NSWorkspace.didTerminateApplicationNotification,
                     NSWorkspace.didLaunchApplicationNotification, NSWorkspace.activeSpaceDidChangeNotification] {
            workspaceObservers.append(workspace.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in self?.refreshEnergy() })
        }
        let suspensionPairs: [(String, Notification.Name, Notification.Name)] = [
            ("sleep", NSWorkspace.willSleepNotification, NSWorkspace.didWakeNotification),
            ("display", NSWorkspace.screensDidSleepNotification, NSWorkspace.screensDidWakeNotification),
            ("session", NSWorkspace.sessionDidResignActiveNotification, NSWorkspace.sessionDidBecomeActiveNotification)
        ]
        for (reason, suspend, resume) in suspensionPairs {
            workspaceObservers.append(workspace.addObserver(forName: suspend, object: nil, queue: .main) { [weak self] _ in
                self?.suspensionReasons.insert(reason)
                self?.refreshEnergy()
            })
            workspaceObservers.append(workspace.addObserver(forName: resume, object: nil, queue: .main) { [weak self] _ in
                guard let self else { return }
                self.suspensionReasons.remove(reason)
                self.refreshEnergy()
            })
        }
        let distributed = DistributedNotificationCenter.default()
        lockObservers.append(distributed.addObserver(forName: Notification.Name("com.apple.screenIsLocked"), object: nil, queue: .main) { [weak self] _ in
            self?.suspensionReasons.insert("lock")
            self?.refreshEnergy()
        })
        lockObservers.append(distributed.addObserver(forName: Notification.Name("com.apple.screenIsUnlocked"), object: nil, queue: .main) { [weak self] _ in
            guard let self else { return }
            self.suspensionReasons.remove("lock")
            self.refreshEnergy()
        })
        for sig in [SIGTERM, SIGINT] {
            signal(sig, SIG_IGN)
            let source = DispatchSource.makeSignalSource(signal: sig, queue: .main)
            source.setEventHandler { NSApp.terminate(nil) }
            source.resume()
            signalSources.append(source)
        }
        refreshEnergy()
        if let seconds = options.exitAfter {
            exitTimer = Timer.scheduledTimer(withTimeInterval: seconds, repeats: false) { [weak self] _ in
                if self?.options.selfTest == true { self?.printSelfTest() }
                else { self?.printRenderMetrics() }
                NSApp.terminate(nil)
            }
        }
    }

    @discardableResult private func rebuildWindows() -> Bool {
        rebuilding = true
        defer { rebuilding = false; refreshEnergy() }
        clickSource.stop()
        if usesSavedSettings && (!persisted.settings.enabled || awaitingState) {
            windows.forEach { $0.orderOut(nil); $0.close() }
            windows.removeAll()
            return true
        }
        let screenChoice = usesSavedSettings ? persisted.settings.screens : options.screens
        let requestedQuality = usesSavedSettings ? persisted.settings.quality : options.quality
        let quality = requestedQuality == "auto" ? autoQuality.tier : requestedQuality
        let fps = usesSavedSettings ? persisted.settings.fps : options.fps
        let selected = NSScreen.screens.filter {
            screenChoice == "all" || (screenChoice == "main" && $0.displayID == CGMainDisplayID()) || $0.stableID == screenChoice
        }
        var next: [DesktopWindow] = []
        do {
            for screen in selected {
                let renderer = try activeScene.map { try AquariumRenderer(directory: $0, quality: quality) }
                renderer?.fps = fps
                renderer?.fatalFailure = { [weak self] in
                    guard let self, !self.terminating else { return }
                    // GPU 失效時安全退出，讓 WindowServer 立即還原原桌面，避免無限重啟。
                    fputs("GPU 渲染失效，安全結束桌面背景；可從主程式重新啟動。\n", stderr)
                    self.cleanup()
                    NSApp.terminate(nil)
                }
                renderer?.useDisplayLink = options.displayLinkExperiment
                renderer?.frameBatchSize = options.framesPerSubmission
                renderer?.useUnretainedCommands = options.displayLinkExperiment
                if options.benchmark1080p {
                    let scale: Double = quality == "low" ? 0.5 : quality == "high" ? 1 : 0.75
                    renderer?.fixedDrawableSize = CGSize(width: 1920 * scale, height: 1080 * scale)
                }
                renderer?.resolutionScale = quality == "low" ? 0.5 : quality == "high" ? 1 : 0.75
                renderer?.particleCount = quality == "low" ? 16 : quality == "high" ? 96 : 48
                let window = DesktopWindow(screen: screen, image: options.image, renderer: renderer)
                if !suspensionReasons.isEmpty { renderer?.pause() }
                next.append(window)
            }
        } catch {
            next.forEach { $0.close() }
            fputs("桌面渲染啟動失敗，保留上一個畫面：\(error)\n", stderr)
            return false
        }
        windows.forEach { $0.orderOut(nil); $0.close() }
        windows = next
        if windows.isEmpty { fputs("找不到指定螢幕，未建立桌面視窗\n", stderr) }
        if diagnosticEnabled { startDiagnostic() }
        updateAudio()
        return true
    }

    private func releaseMainAudio() {
        mainClient = nil
        mainActive = false
        persisted.mainApplication?.hadAudioLease = false
        if usesSavedSettings { try? JSONEncoder().encode(persisted).write(to: stateURL, options: .atomic) }
        updateAudio()
    }

    private func applyIPC(_ envelope: IPCEnvelope, client: String, pid: Int32, duplicate: Bool, completion: @escaping (String?) -> Void) {
        guard !terminating else { completion("stopping"); return }
        guard usesSavedSettings, let settings = envelope.settings else { completion("developmentPreview"); return }
        if duplicate {
            mainClient = client; mainActive = envelope.mainActive ?? false
            persisted.mainApplication = MainApplicationLink.capture(pid: pid, projectPath: envelope.projectPath, active: mainActive)
            mainApplication?.update(persisted.mainApplication)
            try? JSONEncoder().encode(persisted).write(to: stateURL, options: .atomic)
            updateAudio(); completion(nil); return
        }
        var next = persisted
        next.settings = settings
        let promptPermission = settings.tapEnabled && envelope.tapPermissionRequest != nil &&
            UUID(uuidString: envelope.tapPermissionRequest ?? "") != nil &&
            envelope.tapPermissionRequest != persisted.lastTapPermissionRequest
        if promptPermission { next.lastTapPermissionRequest = envelope.tapPermissionRequest }
        next.mainApplication = MainApplicationLink.capture(pid: pid, projectPath: envelope.projectPath, active: envelope.mainActive ?? false)
        if let snapshot = envelope.snapshot, !snapshot.isEmpty { next.snapshot = snapshot }
        if settings.enabled && next.snapshot == nil { completion("missingSnapshot"); return }
        do {
            let scene = try next.snapshot.map { try SnapshotLocation.resolve($0, directory: options.stateDirectory) }
            if settings.enabled, let scene { _ = try VisualScene.load(from: scene.appendingPathComponent("scene.json")) }
            let old = persisted
            let oldScene = activeScene
            let oldMainActive = mainActive
            let oldClient = mainClient
            let oldAwaiting = awaitingState
            awaitingState = false
            mainActive = envelope.mainActive ?? false
            mainClient = client
            if old.settings != settings { audioStartFailed = false }
            persisted = next
            activeScene = scene
            let rebuild = oldAwaiting || old.snapshot != next.snapshot || old.settings.enabled != settings.enabled ||
                old.settings.quality != settings.quality || old.settings.screens != settings.screens
            if rebuild && !rebuildWindows() {
                persisted = old; activeScene = oldScene
                awaitingState = oldAwaiting
                mainActive = oldMainActive; mainClient = oldClient; refreshEnergy(); updateAudio()
                completion("rendererRejected"); return
            }
            if !rebuild { refreshEnergy() }
            if old.settings.startAtLogin != settings.startAtLogin {
                do { try LoginService.setEnabled(settings.startAtLogin) }
                catch {
                    persisted = old; activeScene = oldScene; awaitingState = oldAwaiting
                    mainActive = oldMainActive; mainClient = oldClient; rebuildWindows(); updateAudio()
                    completion("loginRegistrationFailed"); return
                }
            }
            do { try JSONEncoder().encode(next).write(to: stateURL, options: .atomic) }
            catch {
                if old.settings.startAtLogin != settings.startAtLogin { try? LoginService.setEnabled(old.settings.startAtLogin) }
                persisted = old; activeScene = oldScene; awaitingState = oldAwaiting
                mainActive = oldMainActive; mainClient = oldClient; rebuildWindows(); updateAudio()
                completion("persistenceFailed"); return
            }
            mainApplication?.update(next.mainApplication)
            if oldAwaiting {
                startupTimer?.cancel()
                startupTimer = nil
                suspensionReasons.remove("startup")
                refreshEnergy()
            }
            if promptPermission && !AXIsProcessTrusted() {
                // 僅明確的使用者套用動作可提示權限，啟動／重連及背景重送不提示。
                _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
            }
            updateTapMonitoring()
            refreshMenu()
            updateAudio()
            completion(nil)
        } catch { completion("invalidSnapshot") }
    }

    private func updateAudio() {
        guard !terminating else { audio?.stop(); return }
        let settings = persisted.settings
        let allowed = usesSavedSettings && AmbientOwnership.backgroundMayPlay(enabled: settings.enabled,
            muted: settings.muted, volume: settings.volume, paused: !suspensionReasons.isEmpty || renderingScreens.isEmpty, mainActive: mainActive)
        guard allowed else { audio?.stop(); audioStartFailed = false; return }
        // 失敗後等待設定、裝置變更或暫停後恢復，避免每次節能評估重試及洗版。
        guard !audioStartFailed else { return }
        if audio == nil {
            audio = AmbientAudio(offline: options.audioOffline)
            audio?.configurationChanged = { [weak self] in
                self?.audioStartFailed = false
                self?.updateAudio()
            }
        }
        do { try audio?.play(volume: settings.volume) }
        catch {
            audioStartFailed = true
            audio?.stop()
            fputs("環境音無法啟動，背景畫面繼續：\(error)\n", stderr)
        }
    }

    private func refreshEnergy() {
        guard !rebuilding, !refreshingEnergy, !terminating else { return }
        refreshingEnergy = true
        defer { refreshingEnergy = false }
        if usesSavedSettings && persisted.settings.quality == "auto", !renderingScreens.isEmpty, suspensionReasons.isEmpty {
            let previous = autoQuality
            let rows = windows.filter { renderingScreens.contains($0.screen?.stableID ?? "") }.compactMap { $0.renderer?.metrics() }
            if rows.allSatisfy({ ($0["frames"] as? Int ?? 0) >= 90 }),
               let gpu = rows.compactMap({ $0["gpuMovingMilliseconds"] as? Double }).max(),
               autoQuality.observe(gpuMilliseconds: gpu, fps: persisted.settings.fps, now: ProcessInfo.processInfo.systemUptime) != nil {
                if !rebuildWindows() { autoQuality = previous }
            }
        }
        var base = energyMonitor?.sample() ?? EnergyInputs()
        base.systemPaused = !suspensionReasons.isEmpty || (usesSavedSettings && persisted.manuallyPaused == true)
        let primaryTop = NSScreen.screens.first(where: { $0.displayID == CGMainDisplayID() })?.frame.maxY ?? 0
        let frontPID = NSWorkspace.shared.frontmostApplication?.processIdentifier
        let frontWindows: [CGRect]
        if usesSavedSettings && !base.systemPaused && persisted.settings.pauseFullscreen,
           let metadata = CGWindowListCopyWindowInfo(.optionOnScreenOnly, kCGNullWindowID) as? [[String: Any]] {
            frontWindows = metadata.compactMap { window in
                guard (window[kCGWindowOwnerPID as String] as? Int32) == frontPID,
                      (window[kCGWindowLayer as String] as? Int) == 0,
                      (window[kCGWindowAlpha as String] as? Double ?? 1) >= 0.99,
                      let bounds = window[kCGWindowBounds as String] as? [String: Any] else { return nil }
                return CGRect(dictionaryRepresentation: bounds as CFDictionary)
            }
        } else { frontWindows = [] }
        var active = Set<String>()
        for window in windows {
            guard let screen = window.screen else { window.renderer?.pause(); continue }
            var input = base
            input.systemPaused = base.systemPaused || CGDisplayIsAsleep(screen.displayID) != 0
            input.occluded = !window.occlusionState.contains(.visible)
            let frame = CGRect(x: screen.frame.minX, y: primaryTop-screen.frame.maxY, width: screen.frame.width, height: screen.frame.height)
            input.fullscreen = frontWindows.contains { $0.contains(frame.insetBy(dx: 1, dy: 1)) }
            let rate: Int?
            if usesSavedSettings { rate = EnergyPolicy.fps(settings: persisted.settings, input: input) }
            else { rate = input.systemPaused ? nil : options.fps }
            if let rate {
                active.insert(screen.stableID)
                if let renderer = window.renderer, renderer.fps != rate || !renderer.isRunning {
                    renderer.fps = rate
                    renderer.resume()
                }
                if let renderer = window.renderer, !renderer.checkGPUProgress(at: ProcessInfo.processInfo.systemUptime) { return }
            } else { window.renderer?.pause() }
        }
        let wasActive = !renderingScreens.isEmpty
        renderingScreens = active
        if active.isEmpty {
            energyTimer?.cancel()
            energyTimer = nil
            clickSource.stop()
        } else if usesSavedSettings && energyTimer == nil {
            let timer = DispatchSource.makeTimerSource(queue: .main)
            timer.schedule(deadline: .now()+1, repeating: 1, leeway: .milliseconds(100))
            timer.setEventHandler { [weak self] in self?.refreshEnergy() }
            energyTimer = timer
            timer.resume()
        }
        if !wasActive && !active.isEmpty && diagnosticEnabled { startDiagnostic() }
        updateAudio()
        updateTapMonitoring()
        refreshMenu()
    }

    private func updateTapMonitoring() {
        guard usesSavedSettings else { return }
        clickSource.updateActiveScreens(renderingScreens)
        let settings = persisted.settings
        windows.forEach { $0.renderer?.startleEnabled = settings.startleEnabled }
        if !settings.tapSoundEnabled || settings.tapVolume == 0 { tapAudio?.stop() }
        guard !terminating, settings.enabled, settings.tapEnabled, settings.tapConsentVersion == 2,
              !renderingScreens.isEmpty, AXIsProcessTrusted() else {
            clickSource.stop()
            tapAudio?.stop()
            tapStartFailed = false
            return
        }
        guard !clickSource.isRunning, !tapStartFailed else { return }
        tapStartFailed = !clickSource.start { [weak self] click in
            guard let self, !self.terminating, self.persisted.settings.tapEnabled,
                  self.renderingScreens.contains(click.screenId),
                  let window = self.windows.first(where: { $0.screen?.stableID == click.screenId }),
                  let strength = window.renderer?.tap(x: click.x, y: click.y, width: window.frame.width, height: window.frame.height) else { return }
            let settings = self.persisted.settings
            if settings.tapSoundEnabled && settings.tapVolume > 0 {
                if self.tapAudio == nil { self.tapAudio = TapAudio() }
                do { try self.tapAudio?.play(strength: strength, volume: settings.tapVolume) }
                catch { self.tapAudio?.stop(); fputs("敲擊音無法播放，保留視覺效果：\(error)\n", stderr) }
            }
        }
    }

    private func buildMenu() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.title = "MyAqua"
        let menu = NSMenu()
        menu.autoenablesItems = false
        menu.addItem(withTitle: usesSavedSettings ? "水族箱桌面背景" : activeScene == nil ? "靜態平台層預覽" : "水族箱原生渲染預覽", action: nil, keyEquivalent: "")
        menu.addItem(.separator())
        if usesSavedSettings {
            pauseItem = menu.addItem(withTitle: "暫停", action: #selector(togglePause), keyEquivalent: "")
            pauseItem?.target = self
            openItem = menu.addItem(withTitle: "開啟主程式", action: #selector(openMain), keyEquivalent: "")
            openItem?.target = self
            let login = menu.addItem(withTitle: "登入啟動設定…", action: #selector(openLoginSettings), keyEquivalent: "")
            login.target = self
        } else {
            let toggle = menu.addItem(withTitle: "啟用桌面點擊診斷…", action: #selector(toggleDiagnostic), keyEquivalent: "")
            toggle.target = self
        }
        let quit = menu.addItem(withTitle: "結束並還原桌面", action: #selector(quit), keyEquivalent: "")
        quit.target = self
        item.menu = menu
        statusItem = item
        refreshMenu()
    }

    private func refreshMenu() {
        pauseItem?.title = persisted.manuallyPaused == true ? "繼續" : "暫停"
        pauseItem?.isEnabled = persisted.settings.enabled
        openItem?.isEnabled = mainApplication?.canOpen == true
    }

    @objc private func togglePause() {
        let old = persisted.manuallyPaused
        persisted.manuallyPaused = !(old ?? false)
        do { try JSONEncoder().encode(persisted).write(to: stateURL, options: .atomic) }
        catch { persisted.manuallyPaused = old; fputs("無法保存暫停設定：\(error)\n", stderr) }
        refreshEnergy()
    }

    @objc private func openMain() {
        mainApplication?.open { error in
            if let error { fputs("無法開啟主程式：\(error)\n", stderr) }
        }
    }

    @objc private func openLoginSettings() { LoginService.openApprovalSettings() }

    @objc private func toggleDiagnostic(_ sender: NSMenuItem) {
        if diagnosticEnabled {
            diagnosticEnabled = false
            clickSource.stop()
            sender.title = "啟用桌面點擊診斷…"
            return
        }
        let alert = NSAlert()
        alert.messageText = "允許觀察空白桌面的左鍵點擊？"
        alert.informativeText = "只觀察左鍵按下與放開的位置，用來排除拖曳與桌面圖示。不攔截操作、不讀鍵盤、不記錄或上傳座標。需要輔助使用權限來辨識桌面圖示。此階段只增加選單列計數，尚無敲擊動畫。你隨時可從此選單關閉。"
        alert.addButton(withTitle: "允許並檢查權限")
        alert.addButton(withTitle: "取消")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        guard AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary) else {
            let denied = NSAlert()
            denied.messageText = "桌面點擊診斷尚未啟用"
            denied.informativeText = "請在系統設定 → 隱私權與安全性 → 輔助使用中授予 MyAquaWallpaper 權限，再回到此選單啟用。未授權時靜態背景仍可使用。"
            denied.runModal()
            return
        }
        diagnosticEnabled = startDiagnostic()
        sender.title = diagnosticEnabled ? "關閉桌面點擊診斷" : "啟用桌面點擊診斷…"
    }

    @discardableResult private func startDiagnostic() -> Bool {
        guard suspensionReasons.isEmpty, !renderingScreens.isEmpty else { return false }
        clickSource.updateActiveScreens(renderingScreens)
        return clickSource.start { [weak self] click in
            guard let self, self.windows.contains(where: { $0.screen?.stableID == click.screenId }) else { return }
            self.diagnosticCount += 1
            self.statusItem?.button?.title = "MyAqua · \(self.diagnosticCount)"
        }
    }

    private func printSelfTest() {
        let pass = NSApp.activationPolicy() == .accessory && !windows.isEmpty && windows.allSatisfy {
            $0.ignoresMouseEvents && !$0.canBecomeKey && !$0.canBecomeMain && !$0.isKeyWindow &&
            !$0.isMainWindow && $0.styleMask == .borderless && $0.isVisible &&
            $0.level.rawValue < Int(CGWindowLevelForKey(.desktopIconWindow)) &&
            $0.level.rawValue > Int(CGWindowLevelForKey(.desktopWindow))
            && ($0.renderer == nil || (($0.renderer?.metrics()["frames"] as? Int ?? 0) > 0
                                      && ($0.renderer?.metrics()["failedFrames"] as? Int ?? 1) == 0))
        }
        let result: [String: Any] = ["passed": pass, "windows": windows.count,
            "activationPolicy": NSApp.activationPolicy().rawValue, "clickDiagnosticEnabled": diagnosticEnabled,
            "screens": NSScreen.screens.map { ["id": $0.stableID, "widthPoints": $0.frame.width,
                                                "heightPoints": $0.frame.height, "scale": $0.backingScaleFactor] }]
        if let json = try? JSONSerialization.data(withJSONObject: result, options: [.sortedKeys]),
           let text = String(data: json, encoding: .utf8) { print(text) }
        if !pass { cleanup(); Darwin.exit(1) }
    }

    private func printRenderMetrics() {
        var results = windows.compactMap { $0.renderer?.metrics() }
        for index in results.indices {
            results[index]["audio"] = audio?.metrics ?? ["running": false, "decodeCount": 0, "players": 0]
            results[index]["systemPauseReasons"] = suspensionReasons.sorted()
            results[index]["clickMonitoring"] = clickSource.isRunning
            results[index]["tapStatus"] = tapStatus
            results[index]["tapAudio"] = tapAudio?.metrics ?? ["running": false, "buffers": 0, "players": 0]
        }
        guard !results.isEmpty, let data = try? JSONSerialization.data(withJSONObject: results, options: [.sortedKeys]),
              let string = String(data: data, encoding: .utf8) else { return }
        print(string)
    }

    @objc private func quit() { NSApp.terminate(nil) }

    private func cleanup() {
        terminating = true
        energyTimer?.cancel()
        energyTimer = nil
        startupTimer?.cancel()
        startupTimer = nil
        energyMonitor = nil
        if let occlusionObserver { NotificationCenter.default.removeObserver(occlusionObserver) }
        audio?.stop()
        tapAudio?.stop()
        ipc?.stop()
        ipc = nil
        diagnosticEnabled = false
        clickSource.stop()
        exitTimer?.invalidate()
        exitTimer = nil
        if let screenObserver { NotificationCenter.default.removeObserver(screenObserver) }
        workspaceObservers.forEach { NSWorkspace.shared.notificationCenter.removeObserver($0) }
        workspaceObservers.removeAll()
        lockObservers.forEach { DistributedNotificationCenter.default().removeObserver($0) }
        lockObservers.removeAll()
        signalSources.forEach { $0.cancel() }
        signalSources.removeAll()
        windows.forEach { $0.orderOut(nil); $0.close() }
        windows.removeAll()
        if let statusItem { NSStatusBar.system.removeStatusItem(statusItem) }
        statusItem = nil
        instanceLock?.release()
        instanceLock = nil
    }

    func applicationWillTerminate(_ notification: Notification) { cleanup() }
}

do {
    let options = try Options(Array(CommandLine.arguments.dropFirst()))
    if options.tapAudioSelfTest {
        let tapAudio = TapAudio(offline: true)
        let result = try tapAudio.verifyOffline()
        print(String(decoding: try JSONSerialization.data(withJSONObject: result, options: [.sortedKeys]), as: UTF8.self))
        Darwin.exit(0)
    }
    if options.audioSelfTest {
        let result = try AmbientAudio().verifyOffline()
        let data = try JSONSerialization.data(withJSONObject: result, options: [.sortedKeys])
        print(String(decoding: data, as: UTF8.self))
        Darwin.exit(0)
    }
    if let preview = options.renderPreview {
        guard let directory = options.sceneDirectory else { throw SceneError.invalid("需提供 --scene") }
        let renderer = try AquariumRenderer(directory: directory)
        let time = options.tapPreview ? max(0.5, options.previewTime) : options.previewTime
        if options.tapPreview { renderer.previewTap(time: time - 0.35) }
        try renderer.exportPreview(to: preview, time: time)
        print("已輸出原生渲染預覽：\(preview.path)")
        Darwin.exit(0)
    }
    let app = NSApplication.shared
    app.setActivationPolicy(.accessory)
    let delegate = WallpaperDelegate(options: options)
    app.delegate = delegate
    app.run()
} catch {
    fputs("MyAquaWallpaper：\(error)\n", stderr)
    Darwin.exit(2)
}
