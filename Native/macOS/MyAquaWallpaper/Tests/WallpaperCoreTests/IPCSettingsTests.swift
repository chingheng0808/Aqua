import XCTest
@testable import WallpaperCore

final class IPCSettingsTests: XCTestCase {
    func testPersistedRecoveryHintIsOptionalAndRoundTrips() throws {
        let legacy = try JSONDecoder().decode(PersistedWallpaper.self, from: Data("{\"settings\":{}}".utf8))
        XCTAssertNil(legacy.mainApplication)
        XCTAssertNil(legacy.manuallyPaused)
        var state = legacy
        state.manuallyPaused = true
        state.mainApplication = MainApplicationHint(pid: 42, launchedAt: 123, bundlePath: "/Applications/MyAqua.app", projectPath: nil, hadAudioLease: true)
        let restored = try JSONDecoder().decode(PersistedWallpaper.self, from: JSONEncoder().encode(state))
        XCTAssertEqual(restored.manuallyPaused, true)
        XCTAssertEqual(restored.mainApplication?.pid, 42)
        XCTAssertEqual(restored.mainApplication?.hadAudioLease, true)
    }
    func testReconnectionCannotReplayOrChangeAcknowledgedRevision() throws {
        var ledger = IPCRevisionLedger()
        var message = IPCEnvelope(type: "state", session: UUID().uuidString, revision: 3, settings: WallpaperSettings())
        try ledger.commit(message)
        XCTAssertFalse(try ledger.shouldApply(message))
        message.settings?.fps = 24
        XCTAssertThrowsError(try ledger.shouldApply(message))
        message.revision = 2
        XCTAssertThrowsError(try ledger.shouldApply(message))
        message.revision = 4
        XCTAssertTrue(try ledger.shouldApply(message))
        message.session = UUID().uuidString
        message.revision = 1
        XCTAssertTrue(try ledger.shouldApply(message))
    }
    func testDefaultsAndSettingsRoundTrip() throws {
        let settings = try JSONDecoder().decode(WallpaperSettings.self, from: Data("{}".utf8))
        XCTAssertFalse(settings.enabled)
        XCTAssertFalse(settings.tapEnabled)
        XCTAssertFalse(settings.startAtLogin)
        XCTAssertEqual(settings.fps, 30)
        XCTAssertEqual(settings.volume, 0.1)
        XCTAssertEqual(try JSONDecoder().decode(WallpaperSettings.self, from: JSONEncoder().encode(settings)), settings)
        XCTAssertThrowsError(try JSONDecoder().decode(WallpaperSettings.self, from: Data("{\"tapEnabled\":true,\"tapConsentVersion\":1}".utf8)))
        let consented = try JSONDecoder().decode(WallpaperSettings.self, from: Data("{\"tapEnabled\":true,\"tapConsentVersion\":2}".utf8))
        XCTAssertTrue(consented.tapEnabled)
        for payload in ["{\"fps\":0}", "{\"volume\":1.1}", "{\"tapEnabled\":true}", "{\"version\":2}"] {
            XCTAssertThrowsError(try JSONDecoder().decode(WallpaperSettings.self, from: Data(payload.utf8)))
        }
    }

    func testPartialFramesAndOversizeRejection() throws {
        let message = IPCEnvelope(type: "state", session: UUID().uuidString, revision: 1, settings: WallpaperSettings())
        let data = try IPCFrame.encode(message)
        var partial = Data(data.prefix(3))
        XCTAssertNil(try IPCFrame.take(from: &partial))
        partial.append(data.dropFirst(3).dropLast())
        XCTAssertNil(try IPCFrame.take(from: &partial))
        partial.append(data.last!)
        XCTAssertEqual(try IPCFrame.take(from: &partial)?.revision, 1)
        XCTAssertTrue(partial.isEmpty)
        for bytes: [UInt8] in [[0, 0, 0, 0], [0, 1, 0, 1], [255, 255, 255, 255]] {
            var bad = Data(bytes)
            XCTAssertThrowsError(try IPCFrame.take(from: &bad))
        }
    }

    func testRevisionCommittedOnlyAfterApplyAndSessionResetOnReconnect() throws {
        var gate = IPCRevisionGate()
        var message = IPCEnvelope(type: "state", session: UUID().uuidString, revision: 1, settings: WallpaperSettings())
        try gate.validate(message)
        try gate.validate(message)
        try gate.commit(message)
        XCTAssertThrowsError(try gate.validate(message))
        message.revision = 2
        try gate.commit(message)
        message.version = 2
        message.revision = 3
        XCTAssertThrowsError(try gate.validate(message))
        message.version = 1
        message.session = UUID().uuidString
        XCTAssertThrowsError(try gate.validate(message))
        gate = IPCRevisionGate()
        message.revision = 1
        try gate.commit(message)
    }

    func testSnapshotTraversalAndSymlinkAreRejected() throws {
        let temporary = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: temporary, withIntermediateDirectories: true)
        let root = temporary.resolvingSymlinksInPath()
        defer { try? FileManager.default.removeItem(at: root) }
        XCTAssertThrowsError(try SnapshotLocation.resolve("../elsewhere", directory: root))
        let id = UUID().uuidString
        let result = try SnapshotLocation.resolve(id, directory: root)
        try FileManager.default.createDirectory(at: result, withIntermediateDirectories: true)
        try FileManager.default.createSymbolicLink(at: result.appendingPathComponent("scene.json"), withDestinationURL: URL(fileURLWithPath: "/etc/hosts"))
        XCTAssertThrowsError(try SnapshotLocation.resolve(id, directory: root))
    }
}
