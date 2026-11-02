import Foundation

public enum AudioLoop {
    /// 尾段與開頭交叉淡化；新循環的尾→頭沿用原始相鄰樣本，避免邊界跳變。
    public static func seamless(_ input: [Float], crossfadeFrames: Int) throws -> [Float] {
        guard input.count >= 8, input.count <= 10_000_000, input.allSatisfy(\.isFinite), crossfadeFrames >= 2 else {
            throw SceneError.invalid("音訊 PCM")
        }
        let fade = min(crossfadeFrames, input.count / 4)
        var output = Array(input.prefix(input.count - fade))
        for index in 0..<fade {
            let t = Float(index) / Float(fade - 1)
            let weight = t * t * (3 - 2 * t)
            output[index] = input[input.count - fade + index] * (1 - weight) + input[index] * weight
        }
        return output
    }
}

public enum AmbientOwnership {
    public static func backgroundMayPlay(enabled: Bool, muted: Bool, volume: Double, paused: Bool, mainActive: Bool) -> Bool {
        enabled && !muted && volume > 0 && !paused && !mainActive
    }
}
