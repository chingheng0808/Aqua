import Foundation

public enum GlassKnock {
    public static let sampleRate: Double = 22_050
    public static func samples(variant: Int) -> [Float] {
        let count = Int(sampleRate * 0.14)
        let frequency = 1700 + Double(variant % 4) * 173
        return (0..<count).map { index in
            let t = Double(index) / sampleRate
            let attack = min(1, t / 0.0015)
            let release = min(1, max(0, (0.14 - t) / 0.02))
            let resonance = sin(t * frequency * 2 * .pi) + 0.45 * sin(t * frequency * 3.31 * .pi) +
                0.18 * sin(t * frequency * 5.13 * .pi)
            return Float(resonance * exp(-t * 38) * attack * release * 0.34)
        }
    }
}
