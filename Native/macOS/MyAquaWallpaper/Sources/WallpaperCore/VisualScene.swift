import Foundation

public struct VisualMesh: Codable {
    public var vertices: [Float]
    public var indices: [UInt32]
}

public struct VisualInstance: Codable {
    public var mesh: Int
    public var transform: [Float]
    public var tint: [Float]
    public var atlas: [Float]
    public var animation: [Float]
}

public struct VisualScene: Codable {
    public var version: Int
    public var width: Int
    public var height: Int
    public var viewProjection: [Float]
    public var tankMin: [Float]
    public var tankMax: [Float]
    public var meshes: [VisualMesh]
    public var instances: [VisualInstance]

    public static func load(from url: URL) throws -> VisualScene {
        let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
        guard size > 0, size <= 32 * 1024 * 1024 else { throw SceneError.invalid("快照大小") }
        let result = try JSONDecoder().decode(VisualScene.self, from: Data(contentsOf: url))
        try result.validate()
        return result
    }

    public func validate() throws {
        guard version == 1, (64...4096).contains(width), (64...4096).contains(height),
              viewProjection.count == 16, viewProjection.allSatisfy(\.isFinite),
              tankMin.count == 3, tankMax.count == 3, tankMin.allSatisfy(\.isFinite), tankMax.allSatisfy(\.isFinite),
              zip(tankMin, tankMax).allSatisfy({ $0 < $1 }),
              !meshes.isEmpty, meshes.count <= 512, instances.count <= 8192 else { throw SceneError.invalid("快照標頭") }
        var vertexCount = 0
        for mesh in meshes {
            guard !mesh.vertices.isEmpty, mesh.vertices.count % 16 == 0,
                  mesh.vertices.allSatisfy(\.isFinite), !mesh.indices.isEmpty, mesh.indices.count % 3 == 0,
                  mesh.indices.count <= 3_000_000,
                  mesh.indices.allSatisfy({ $0 < mesh.vertices.count / 16 }) else { throw SceneError.invalid("網格") }
            vertexCount += mesh.vertices.count / 16
        }
        guard vertexCount <= 500_000 else { throw SceneError.invalid("網格總量") }
        for instance in instances {
            guard meshes.indices.contains(instance.mesh), instance.transform.count == 16,
                  instance.tint.count == 4, instance.atlas.count == 4, instance.animation.count == 4,
                  [instance.transform, instance.tint, instance.atlas, instance.animation].allSatisfy({ $0.allSatisfy(\.isFinite) }),
                  [Float(0), 1, 2].contains(instance.animation[0]),
                  instance.atlas.allSatisfy({ (0...1).contains($0) }),
                  instance.atlas[0] + instance.atlas[2] <= 1.001,
                  instance.atlas[1] + instance.atlas[3] <= 1.001 else { throw SceneError.invalid("實例") }
        }
    }
}

public enum SceneError: Error, CustomStringConvertible {
    case invalid(String)
    public var description: String {
        switch self { case .invalid(let reason): return "視覺場景無效：\(reason)" }
    }
}
