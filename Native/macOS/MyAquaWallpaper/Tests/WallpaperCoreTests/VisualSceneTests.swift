import XCTest
@testable import WallpaperCore

final class VisualSceneTests: XCTestCase {
    private func fixture() -> VisualScene {
        VisualScene(version: 1, width: 1920, height: 1080,
                    viewProjection: [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1],
                    tankMin: [-1, 0, -1], tankMax: [1, 1, 1],
                    meshes: [VisualMesh(vertices: Array(repeating: 0, count: 48), indices: [0, 1, 2])],
                    instances: [VisualInstance(mesh: 0, transform: Array(repeating: 0, count: 16),
                                               tint: [1, 1, 1, 1], atlas: [0, 0, 1, 1], animation: [1, 0, 1, -1])])
    }

    func testRoundTripAndVersionRejection() throws {
        var scene = fixture()
        let encoded = try JSONEncoder().encode(scene)
        try JSONDecoder().decode(VisualScene.self, from: encoded).validate()
        scene.version = 2
        XCTAssertThrowsError(try scene.validate())
    }

    func testInvalidMeshAndInstanceCannotReachGPU() {
        var scene = fixture()
        scene.meshes[0].indices[1] = 3
        XCTAssertThrowsError(try scene.validate())
        scene = fixture()
        scene.instances[0].mesh = 1
        XCTAssertThrowsError(try scene.validate())
        scene = fixture()
        scene.instances[0].transform[0] = .nan
        XCTAssertThrowsError(try scene.validate())
        scene = fixture()
        scene.instances[0].atlas = [0.9, 0, 1, 1]
        XCTAssertThrowsError(try scene.validate())
        scene = fixture()
        scene.tankMax[0] = -2
        XCTAssertThrowsError(try scene.validate())
    }
}
