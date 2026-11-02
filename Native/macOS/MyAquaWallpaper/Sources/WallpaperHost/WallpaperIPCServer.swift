import Foundation
import Darwin
import WallpaperCore
import AppKit

/// 單一同使用者 peer；讀取由 kernel 喚醒，沒有輪詢或無界主執行緒佇列。
final class WallpaperIPCServer {
    typealias Apply = (IPCEnvelope, String, Int32, Bool, @escaping (String?) -> Void) -> Void
    private let queue = DispatchQueue(label: "MyAqua.wallpaper-ipc", qos: .utility)
    private let queueKey = DispatchSpecificKey<UInt8>()
    private let path: String
    private let apply: Apply
    private var listener: DispatchSourceRead?
    private var peer: Peer?
    private var revisions = IPCRevisionLedger()
    private var displays: [IPCDisplay] = []
    private let disconnected: (String) -> Void
    private let audioStatus: () -> IPCAudioStatus?
    private let currentSettings: () -> WallpaperSettings?
    private let tapStatus: () -> String?

    private final class Peer {
        let fd: Int32
        let id = UUID().uuidString
        let pid: Int32
        let onClose: (String) -> Void
        var source: DispatchSourceRead?
        var suspended = false
        var bytes = Data()
        var gate = IPCRevisionGate()
        var closed = false
        init(fd: Int32, pid: Int32, onClose: @escaping (String) -> Void) { self.fd = fd; self.pid = pid; self.onClose = onClose }
        func close() {
            guard !closed else { return }
            closed = true
            if suspended { source?.resume(); suspended = false }
            source?.cancel()
            source = nil
            Darwin.close(fd)
            onClose(id)
        }
        deinit { close() }
    }

    init(directory: URL, disconnected: @escaping (String) -> Void = { _ in }, audioStatus: @escaping () -> IPCAudioStatus? = { nil }, currentSettings: @escaping () -> WallpaperSettings? = { nil }, tapStatus: @escaping () -> String? = { nil }, apply: @escaping Apply) throws {
        path = directory.appendingPathComponent("control.sock").path
        self.apply = apply
        self.disconnected = disconnected
        self.audioStatus = audioStatus
        self.currentSettings = currentSettings
        self.tapStatus = tapStatus
        queue.setSpecific(key: queueKey, value: 1)
        var address = sockaddr_un()
        address.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8) + [0]
        guard bytes.count <= MemoryLayout.size(ofValue: address.sun_path) else { throw SceneError.invalid("IPC 路徑過長") }
        var info = stat()
        if lstat(path, &info) == 0 {
            guard (info.st_mode & S_IFMT) == S_IFSOCK, info.st_uid == getuid() else { throw SceneError.invalid("IPC 路徑已存在") }
            guard unlink(path) == 0 else { throw SceneError.invalid("舊 IPC 清理") }
        }
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { throw SceneError.invalid("IPC socket") }
        do {
            withUnsafeMutableBytes(of: &address.sun_path) { destination in destination.copyBytes(from: bytes) }
            let length = socklen_t(MemoryLayout<sockaddr_un>.size)
            address.sun_len = UInt8(length)
            let result = withUnsafePointer(to: &address) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { Darwin.bind(fd, $0, length) }
            }
            guard result == 0, chmod(path, 0o600) == 0, listen(fd, 1) == 0,
                  fcntl(fd, F_SETFL, O_NONBLOCK) == 0,
                  fcntl(fd, F_SETFD, FD_CLOEXEC) == 0 else { throw SceneError.invalid("IPC bind/listen") }
            let source = DispatchSource.makeReadSource(fileDescriptor: fd, queue: queue)
            source.setEventHandler { [weak self] in self?.acceptPeer(fd) }
            source.setCancelHandler { Darwin.close(fd) }
            listener = source
            source.resume()
        } catch { Darwin.close(fd); unlink(path); throw error }
    }

    private func acceptPeer(_ listenerFD: Int32) {
        // 每次 callback 最多八次 accept；只保留一個 peer，避免連線洪水累積記憶體。
        for _ in 0..<8 {
            let fd = accept(listenerFD, nil, nil)
            if fd < 0 { return }
            var uid: uid_t = 0
            var gid: gid_t = 0
            var pid: pid_t = 0
            var pidLength = socklen_t(MemoryLayout<pid_t>.size)
            guard getpeereid(fd, &uid, &gid) == 0, uid == getuid(), peer == nil || peer?.closed == true,
                  getsockopt(fd, SOL_LOCAL, LOCAL_PEERPID, &pid, &pidLength) == 0,
                  fcntl(fd, F_SETFL, O_NONBLOCK) == 0,
                  fcntl(fd, F_SETFD, FD_CLOEXEC) == 0 else { Darwin.close(fd); continue }
            var noSignal: Int32 = 1
            setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &noSignal, socklen_t(MemoryLayout<Int32>.size))
            let callback = disconnected
            let client = Peer(fd: fd, pid: pid) { id in DispatchQueue.main.async { callback(id) } }
            let source = DispatchSource.makeReadSource(fileDescriptor: fd, queue: queue)
            client.source = source
            source.setEventHandler { [weak self, weak client] in
                guard let self, let client else { return }
                self.receive(client)
            }
            peer = client
            source.resume()
        }
    }

    private func receive(_ client: Peer) {
        guard !client.closed else { return }
        var chunk = [UInt8](repeating: 0, count: 4096)
        let count = recv(client.fd, &chunk, chunk.count, 0)
        guard count > 0 else {
            if count == 0 || (errno != EAGAIN && errno != EINTR) { client.close() }
            return
        }
        client.bytes.append(contentsOf: chunk.prefix(count))
        do {
            guard let envelope = try IPCFrame.take(from: &client.bytes) else { return }
            // 每個 ACK 前只允許一個訊息；主執行緒忙碌時讓 socket 提供 backpressure。
            guard client.bytes.isEmpty else { throw SceneError.invalid("IPC 不接受 pipelining") }
            let duplicate = try !revisions.shouldApply(envelope)
            try client.gate.validate(envelope, allowingAcknowledged: duplicate)
            client.source?.suspend()
            client.suspended = true
            DispatchQueue.main.async { [weak self, weak client] in
                guard let self, let client else { return }
                self.apply(envelope, client.id, client.pid, duplicate) { [weak self, weak client] error in
                    guard let self, let client else { return }
                    let displays = NSScreen.screens.map { IPCDisplay(id: $0.stableID, name: $0.localizedName,
                                                                   width: Int($0.frame.width), height: Int($0.frame.height)) }
                    let audio = self.audioStatus()
                    let settings = self.currentSettings()
                    let login = LoginService.status
                    let tap = self.tapStatus()
                    self.queue.async {
                        guard !client.closed else { return }
                        if error == nil {
                            try? client.gate.commit(envelope)
                            try? self.revisions.commit(envelope)
                            self.displays = displays
                        }
                        self.reply(client, envelope: envelope, error: error, displays: displays, audio: audio, settings: settings, login: login, tap: tap)
                        if client.suspended { client.source?.resume(); client.suspended = false }
                    }
                }
            }
        } catch { client.close() }
    }

    private func reply(_ client: Peer, envelope: IPCEnvelope, error: String?, displays: [IPCDisplay], audio: IPCAudioStatus?, settings: WallpaperSettings?, login: String, tap: String?) {
        do {
            var response = IPCEnvelope(type: error == nil ? "ack" : "error", session: envelope.session,
                                       revision: envelope.revision, error: error)
            response.displays = displays
            response.mainActive = envelope.mainActive
            response.audio = audio
            response.settings = settings
            response.loginStatus = login
            response.helperPID = getpid()
            response.tapStatus = tap
            if error == nil { response.snapshot = envelope.snapshot }
            let data = try IPCFrame.encode(response)
            let written = data.withUnsafeBytes { send(client.fd, $0.baseAddress, data.count, 0) }
            // ACK 只有數百 bytes；若 peer 不接收，不等待、不排無界寫入佇列，直接斷線重連。
            if written != data.count { client.close() }
        } catch { client.close() }
    }

    func stop() {
        if DispatchQueue.getSpecific(key: queueKey) == 1 { cleanup() }
        else { queue.sync { cleanup() } }
    }

    private func cleanup() {
        peer?.close()
        peer = nil
        listener?.cancel()
        listener = nil
        unlink(path)
    }

    deinit { stop() }
}
