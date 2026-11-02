import Foundation

public struct WallpaperSettings: Codable, Equatable {
    public var version = 1
    public var enabled = false
    public var screens = "main"
    public var quality = "auto"
    public var fps = 30
    public var volume: Double = 0.1
    public var muted = false
    public var pauseFullscreen = true
    public var pauseOccluded = true
    public var reduceOnBattery = true
    public var reduceWhenIdle = true
    public var startAtLogin = false
    public var tapEnabled = false
    public var tapSoundEnabled = true
    public var tapVolume: Double = 0.15
    public var startleEnabled = true
    public var tapConsentVersion = 0

    public init() {}

    private enum CodingKeys: String, CodingKey, CaseIterable {
        case version, enabled, screens, quality, fps, volume, muted, pauseFullscreen, pauseOccluded
        case reduceOnBattery, reduceWhenIdle, startAtLogin, tapEnabled, tapSoundEnabled, tapVolume, startleEnabled, tapConsentVersion
    }

    public init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = try c.decodeIfPresent(Int.self, forKey: .version) ?? version
        enabled = try c.decodeIfPresent(Bool.self, forKey: .enabled) ?? enabled
        screens = try c.decodeIfPresent(String.self, forKey: .screens) ?? screens
        quality = try c.decodeIfPresent(String.self, forKey: .quality) ?? quality
        fps = try c.decodeIfPresent(Int.self, forKey: .fps) ?? fps
        volume = try c.decodeIfPresent(Double.self, forKey: .volume) ?? volume
        muted = try c.decodeIfPresent(Bool.self, forKey: .muted) ?? muted
        pauseFullscreen = try c.decodeIfPresent(Bool.self, forKey: .pauseFullscreen) ?? pauseFullscreen
        pauseOccluded = try c.decodeIfPresent(Bool.self, forKey: .pauseOccluded) ?? pauseOccluded
        reduceOnBattery = try c.decodeIfPresent(Bool.self, forKey: .reduceOnBattery) ?? reduceOnBattery
        reduceWhenIdle = try c.decodeIfPresent(Bool.self, forKey: .reduceWhenIdle) ?? reduceWhenIdle
        startAtLogin = try c.decodeIfPresent(Bool.self, forKey: .startAtLogin) ?? startAtLogin
        tapEnabled = try c.decodeIfPresent(Bool.self, forKey: .tapEnabled) ?? tapEnabled
        tapSoundEnabled = try c.decodeIfPresent(Bool.self, forKey: .tapSoundEnabled) ?? tapSoundEnabled
        tapVolume = try c.decodeIfPresent(Double.self, forKey: .tapVolume) ?? tapVolume
        startleEnabled = try c.decodeIfPresent(Bool.self, forKey: .startleEnabled) ?? startleEnabled
        tapConsentVersion = try c.decodeIfPresent(Int.self, forKey: .tapConsentVersion) ?? tapConsentVersion
        if let id = UUID(uuidString: screens) { screens = id.uuidString }
        try validate()
    }

    public func validate() throws {
        guard version == 1, [15, 24, 30, 60].contains(fps), ["low", "medium", "high", "auto"].contains(quality),
              screens == "main" || screens == "all" || UUID(uuidString: screens) != nil,
              volume.isFinite, (0...1).contains(volume), tapVolume.isFinite, (0...1).contains(tapVolume),
              !tapEnabled || tapConsentVersion == 2 else { throw SceneError.invalid("桌面設定") }
    }
}

public struct PersistedWallpaper: Codable {
    public var settings = WallpaperSettings()
    public var snapshot: String?
    public var mainApplication: MainApplicationHint?
    public var manuallyPaused: Bool?
    public var lastTapPermissionRequest: String?
    public init() {}
}

public struct MainApplicationHint: Codable {
    public var pid: Int32
    public var launchedAt: Double
    public var bundlePath: String
    public var projectPath: String?
    public var hadAudioLease: Bool
    public init(pid: Int32, launchedAt: Double, bundlePath: String, projectPath: String?, hadAudioLease: Bool) {
        self.pid = pid; self.launchedAt = launchedAt; self.bundlePath = bundlePath
        self.projectPath = projectPath; self.hadAudioLease = hadAudioLease
    }
}

public enum SnapshotLocation {
    public static func resolve(_ identifier: String, directory: URL) throws -> URL {
        guard UUID(uuidString: identifier) != nil else { throw SceneError.invalid("快照識別碼") }
        let root = directory.resolvingSymlinksInPath().appendingPathComponent("Snapshots", isDirectory: true).standardizedFileURL
        let result = root.appendingPathComponent(identifier, isDirectory: true).standardizedFileURL
        guard root.resolvingSymlinksInPath().path == root.path,
              result.resolvingSymlinksInPath().path == result.path else { throw SceneError.invalid("快照符號連結") }
        for name in ["scene.json", "atlas.png", "background.png"] {
            let file = result.appendingPathComponent(name)
            guard file.resolvingSymlinksInPath().path == file.path else { throw SceneError.invalid("素材符號連結") }
        }
        return result
    }
}
