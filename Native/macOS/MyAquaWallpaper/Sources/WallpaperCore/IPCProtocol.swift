import Foundation
import CryptoKit

public struct IPCEnvelope: Codable {
    public var version = 1
    public var type: String
    public var session: String
    public var revision: UInt64
    public var settings: WallpaperSettings?
    public var snapshot: String?
    public var error: String?
    public var displays: [IPCDisplay]?
    public var mainActive: Bool?
    public var audio: IPCAudioStatus?
    public var projectPath: String?
    public var loginStatus: String?
    public var helperPID: Int32?
    public var tapPermissionRequest: String?
    public var tapStatus: String?

    public init(type: String, session: String, revision: UInt64, settings: WallpaperSettings? = nil, snapshot: String? = nil, error: String? = nil) {
        self.type = type; self.session = session; self.revision = revision
        self.settings = settings; self.snapshot = snapshot; self.error = error
    }
}

public struct IPCAudioStatus: Codable {
    public var running: Bool
    public var decodeCount: Int
    public var players: Int
    public init(running: Bool, decodeCount: Int, players: Int) { self.running = running; self.decodeCount = decodeCount; self.players = players }
}

public enum IPCFrame {
    public static let maximumBytes = 65_536

    public static func encode(_ envelope: IPCEnvelope) throws -> Data {
        let payload = try JSONEncoder().encode(envelope)
        guard !payload.isEmpty, payload.count <= maximumBytes else { throw SceneError.invalid("IPC 訊息上限") }
        let length = UInt32(payload.count)
        var result = Data([UInt8((length >> 24) & 255), UInt8((length >> 16) & 255), UInt8((length >> 8) & 255), UInt8(length & 255)])
        result.append(payload)
        return result
    }

    public static func take(from buffer: inout Data) throws -> IPCEnvelope? {
        guard buffer.count <= maximumBytes + 4 else { throw SceneError.invalid("IPC 緩衝上限") }
        guard buffer.count >= 4 else { return nil }
        let bytes = Array(buffer.prefix(4))
        let length = bytes.reduce(UInt32(0)) { ($0 << 8) | UInt32($1) }
        guard length > 0, length <= maximumBytes else { throw SceneError.invalid("IPC 訊息長度") }
        guard buffer.count >= Int(length) + 4 else { return nil }
        let payload = Data(buffer.dropFirst(4).prefix(Int(length)))
        let envelope = try JSONDecoder().decode(IPCEnvelope.self, from: payload)
        buffer = Data(buffer.dropFirst(Int(length) + 4))
        return envelope
    }
}

public struct IPCRevisionGate {
    private var session: String?
    private var revision: UInt64 = 0
    public init() {}

    public func validate(_ envelope: IPCEnvelope, allowingAcknowledged: Bool = false) throws {
        guard envelope.version == 1, envelope.type == "state", UUID(uuidString: envelope.session) != nil,
              envelope.revision > revision || (allowingAcknowledged && envelope.revision == revision && revision > 0),
              session == nil || envelope.session == session,
              let settings = envelope.settings else { throw SceneError.invalid("IPC 版本／序號／類型") }
        try settings.validate()
        if let snapshot = envelope.snapshot, !snapshot.isEmpty, UUID(uuidString: snapshot) == nil { throw SceneError.invalid("IPC 快照") }
    }

    public mutating func commit(_ envelope: IPCEnvelope) throws {
        try validate(envelope)
        session = envelope.session
        revision = envelope.revision
    }
}

public struct IPCDisplay: Codable {
    public let id: String
    public let name: String
    public let width: Int
    public let height: Int
    public init(id: String, name: String, width: Int, height: Int) {
        self.id = id; self.name = name; self.width = width; self.height = height
    }
}

/// 跨重連保留最近八個 session；相同序號僅在內容相同時重送 ACK，不重複套用。
public struct IPCRevisionLedger {
    private var entries: [String: (UInt64, Data)] = [:]
    private var order: [String] = []
    public init() {}

    private func digest(_ envelope: IPCEnvelope) throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        return Data(SHA256.hash(data: try encoder.encode(envelope)))
    }

    public func shouldApply(_ envelope: IPCEnvelope) throws -> Bool {
        try IPCRevisionGate().validate(envelope)
        guard let previous = entries[envelope.session] else { return true }
        guard envelope.revision >= previous.0 else { throw SceneError.invalid("IPC 過期序號") }
        if envelope.revision == previous.0 {
            guard try digest(envelope) == previous.1 else { throw SceneError.invalid("IPC 同序號不同內容") }
            return false
        }
        return true
    }

    public mutating func commit(_ envelope: IPCEnvelope) throws {
        guard try shouldApply(envelope) else { return }
        if entries[envelope.session] == nil { order.append(envelope.session) }
        entries[envelope.session] = (envelope.revision, try digest(envelope))
        while order.count > 8 { entries.removeValue(forKey: order.removeFirst()) }
    }
}
