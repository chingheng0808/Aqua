import AVFoundation
import WallpaperCore

/// 全部螢幕共用一個引擎、兩個固定播放器；解碼的 PCM 在暫停／喚醒間重用。
final class AmbientAudio {
    private let engine = AVAudioEngine()
    private var players: [AVAudioPlayerNode] = []
    private var buffers: [AVAudioPCMBuffer] = []
    private(set) var decodeCount = 0
    private var configurationObserver: NSObjectProtocol?
    private let offline: Bool
    private var manualConfigured = false
    var configurationChanged: (() -> Void)?

    init(offline: Bool = false) {
        self.offline = offline
        configurationObserver = NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange,
            object: engine, queue: .main) { [weak self] _ in
                self?.stop()
                self?.configurationChanged?()
            }
    }

    private func prepare() throws {
        guard buffers.isEmpty else { return }
        var decoded: [AVAudioPCMBuffer] = []
        for name in ["WaterFlow", "Bubbles"] {
            guard let url = HostResources.url(forResource: name, withExtension: "wav", subdirectory: "Audio") else {
                throw SceneError.invalid("環境音資源")
            }
            let file = try AVAudioFile(forReading: url, commonFormat: .pcmFormatFloat32, interleaved: false)
            guard file.length > 8, file.length < 2_000_000,
                  let original = AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: AVAudioFrameCount(file.length)) else {
                throw SceneError.invalid("環境音長度")
            }
            try file.read(into: original)
            let fade = max(2, Int(file.processingFormat.sampleRate * 0.04))
            let count = Int(original.frameLength)
            let reduced = count - min(fade, count / 4)
            guard let output = AVAudioPCMBuffer(pcmFormat: original.format, frameCapacity: AVAudioFrameCount(reduced)),
                  let source = original.floatChannelData, let target = output.floatChannelData else { throw SceneError.invalid("環境音格式") }
            output.frameLength = AVAudioFrameCount(reduced)
            for channel in 0..<Int(original.format.channelCount) {
                let samples = Array(UnsafeBufferPointer(start: source[channel], count: count))
                let loop = try AudioLoop.seamless(samples, crossfadeFrames: fade)
                loop.withUnsafeBufferPointer { target[channel].update(from: $0.baseAddress!, count: loop.count) }
            }
            decoded.append(output)
        }
        buffers = decoded
        decodeCount += decoded.count
        for buffer in buffers {
            let player = AVAudioPlayerNode()
            engine.attach(player)
            engine.connect(player, to: engine.mainMixerNode, format: buffer.format)
            players.append(player)
        }
    }

    func play(volume: Double) throws {
        try prepare()
        if offline && !manualConfigured {
            guard let format = AVAudioFormat(standardFormatWithSampleRate: 44_100, channels: 1) else { throw SceneError.invalid("離線格式") }
            try engine.enableManualRenderingMode(.offline, format: format, maximumFrameCount: 1024)
            manualConfigured = true
        }
        engine.mainMixerNode.outputVolume = Float(volume)
        players[0].volume = 0.65
        players[1].volume = 0.3
        guard !engine.isRunning else { return }
        for (index, player) in players.enumerated() {
            player.scheduleBuffer(buffers[index], at: nil, options: .loops)
        }
        engine.prepare()
        do { try engine.start() }
        catch { stop(); throw error }
        players.forEach { $0.play() }
    }

    func stop() {
        players.forEach { $0.stop() }
        engine.stop()
    }

    var metrics: [String: Any] { ["running": engine.isRunning, "decodeCount": decodeCount, "players": players.count] }
    var status: IPCAudioStatus { IPCAudioStatus(running: engine.isRunning, decodeCount: decodeCount, players: players.count) }

    /// 離線 DSP 驗證，不播放到使用者揚聲器，也不需要麥克風權限。
    func verifyOffline() throws -> [String: Any] {
        try prepare()
        guard let format = AVAudioFormat(standardFormatWithSampleRate: 44_100, channels: 1),
              let output = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 1024) else { throw SceneError.invalid("離線音訊格式") }
        try engine.enableManualRenderingMode(.offline, format: format, maximumFrameCount: 1024)
        var maximum: Float = 0
        for _ in 0..<4 {
            try play(volume: 0.1)
            for _ in 0..<300 {
                let status = try engine.renderOffline(1024, to: output)
                guard status == .success else { throw SceneError.invalid("離線音訊未產生") }
                if let samples = output.floatChannelData?[0] {
                    for frame in 0..<Int(output.frameLength) { maximum = max(maximum, abs(samples[frame])) }
                }
            }
            stop()
        }
        guard maximum > 0, decodeCount == 2, players.count == 2, !engine.isRunning else { throw SceneError.invalid("循環／暫停音訊驗證") }
        return ["passed": true, "peak": maximum, "cycles": 4, "decodeCount": decodeCount, "players": players.count]
    }

    deinit {
        if let configurationObserver { NotificationCenter.default.removeObserver(configurationObserver) }
        stop()
    }
}
