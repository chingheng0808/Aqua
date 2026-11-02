import AVFoundation
import WallpaperCore

/// 四個預合成版本、兩個固定聲道；連點只重排緩衝，不重建音源。
final class TapAudio {
    private let engine = AVAudioEngine()
    private var buffers: [AVAudioPCMBuffer] = []
    private var players: [AVAudioPlayerNode] = []
    private var rates: [AVAudioUnitVarispeed] = []
    private var stopTimer: DispatchSourceTimer?
    private var next = 0
    private var seed: UInt32 = 0x5837
    private let offline: Bool
    var metrics: [String: Any] { ["running": engine.isRunning, "buffers": buffers.count, "players": players.count] }
    private var observer: NSObjectProtocol?

    init(offline: Bool = false) {
        self.offline = offline
        observer = NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: engine,
            queue: .main) { [weak self] _ in self?.stop() }
    }

    private func prepare() throws {
        guard buffers.isEmpty else { return }
        guard let format = AVAudioFormat(standardFormatWithSampleRate: GlassKnock.sampleRate, channels: 1) else {
            throw SceneError.invalid("敲擊音格式")
        }
        var prepared: [AVAudioPCMBuffer] = []
        for variant in 0..<4 {
            let samples = GlassKnock.samples(variant: variant)
            guard let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(samples.count)),
                  let target = buffer.floatChannelData?[0] else { throw SceneError.invalid("敲擊音緩衝") }
            buffer.frameLength = AVAudioFrameCount(samples.count)
            samples.withUnsafeBufferPointer { target.update(from: $0.baseAddress!, count: samples.count) }
            prepared.append(buffer)
        }
        buffers = prepared
        for _ in 0..<2 {
            let player = AVAudioPlayerNode()
            let rate = AVAudioUnitVarispeed()
            engine.attach(player)
            engine.attach(rate)
            engine.connect(player, to: rate, format: format)
            engine.connect(rate, to: engine.mainMixerNode, format: format)
            players.append(player)
            rates.append(rate)
        }
        if offline { try engine.enableManualRenderingMode(.offline, format: format, maximumFrameCount: 512) }
    }

    func play(strength: Float, volume: Double) throws {
        guard volume > 0, strength > 0 else { return }
        try prepare()
        if !engine.isRunning { try engine.start() }
        seed = 1_664_525 &* seed &+ 1_013_904_223
        let index = next
        next = (next + 1) % players.count
        players[index].stop()
        rates[index].rate = 0.96 + Float(seed & 255) / 255 * 0.08
        players[index].volume = Float(volume) * strength
        players[index].scheduleBuffer(buffers[Int((seed >> 8) % 4)], at: nil)
        players[index].play()
        if stopTimer == nil {
            let timer = DispatchSource.makeTimerSource(queue: .main)
            timer.setEventHandler { [weak self] in self?.stop() }
            stopTimer = timer
            timer.schedule(deadline: .now() + 0.6)
            timer.resume()
        } else { stopTimer?.schedule(deadline: .now() + 0.6) }
    }

    func stop() {
        stopTimer?.cancel()
        stopTimer = nil
        players.forEach { $0.stop() }
        engine.stop()
    }

    func verifyOffline() throws -> [String: Any] {
        guard offline else { throw SceneError.invalid("敲擊測試必須離線") }
        try prepare()
        guard let output = AVAudioPCMBuffer(pcmFormat: buffers[0].format, frameCapacity: 512) else { throw SceneError.invalid("敲擊測試配置") }
        var peak: Float = 0
        for _ in 0..<8 {
            try play(strength: 1, volume: 0.15)
            for _ in 0..<12 {
                guard try engine.renderOffline(512, to: output) == .success else { throw SceneError.invalid("敲擊離線 DSP") }
                if let samples = output.floatChannelData?[0] {
                    for frame in 0..<Int(output.frameLength) { peak = max(peak, abs(samples[frame])) }
                }
            }
            stop()
        }
        guard peak > 0, buffers.count == 4, players.count == 2 else { throw SceneError.invalid("敲擊聲池化") }
        return ["passed": true, "peak": peak, "buffers": buffers.count, "players": players.count]
    }

    deinit {
        if let observer { NotificationCenter.default.removeObserver(observer) }
        stop()
    }
}
