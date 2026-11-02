import XCTest
@testable import WallpaperCore

final class AudioLoopTests: XCTestCase {
    func testCrossfadeKeepsSeamOnAdjacentSourceSamples() throws {
        let input = (0..<100).map { Float($0) }
        let output = try AudioLoop.seamless(input, crossfadeFrames: 10)
        XCTAssertEqual(output.count, 90)
        XCTAssertEqual(output.last!, 89)
        XCTAssertEqual(output.first!, 90)
        XCTAssertEqual(output[9], input[9])
        XCTAssertEqual(output[10], input[10])
        XCTAssertThrowsError(try AudioLoop.seamless([.nan, 0], crossfadeFrames: 4))
    }

    func testPauseMuteAndMainAppTakePriority() {
        XCTAssertTrue(AmbientOwnership.backgroundMayPlay(enabled: true, muted: false, volume: 0.1, paused: false, mainActive: false))
        for reason in 0..<5 {
            XCTAssertFalse(AmbientOwnership.backgroundMayPlay(enabled: reason != 0, muted: reason == 1,
                volume: reason == 2 ? 0 : 0.1, paused: reason == 3, mainActive: reason == 4))
        }
    }
}
