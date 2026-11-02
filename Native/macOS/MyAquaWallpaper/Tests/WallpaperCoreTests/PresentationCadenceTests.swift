import XCTest
@testable import WallpaperCore

final class PresentationCadenceTests: XCTestCase {
    func testJitterDoesNotHalveTheRequestedFrameRate() {
        for fps in [15, 24, 30, 60] {
            var cadence = PresentationCadence()
            var accepted = 0
            for index in 0..<(fps * 60) {
                let jitter = index % 2 == 0 ? -0.0003 : 0.0003
                if cadence.begin(at: 1 + Double(index) / Double(fps) + jitter, fps: fps) { accepted += 1 }
            }
            XCTAssertEqual(accepted, fps * 60)
        }
    }

    func testHighFrequencyCallbacksKeepTheLongTermCeiling() {
        for fps in [15, 24, 30, 60] {
            var cadence = PresentationCadence()
            var accepted = 0
            for index in 0..<60_000 {
                if cadence.begin(at: Double(index) / 1000, fps: fps) { accepted += 1 }
            }
            XCTAssertLessThanOrEqual(accepted, fps * 60 + 1)
            XCTAssertGreaterThan(accepted, fps * 59)
        }
    }

    func testResumeDoesNotCatchUpOrProduceAnImmediateBurst() {
        var cadence = PresentationCadence()
        XCTAssertTrue(cadence.begin(at: 1, fps: 30))
        XCTAssertTrue(cadence.begin(at: 100, fps: 30))
        XCTAssertFalse(cadence.begin(at: 100.001, fps: 30))
        XCTAssertFalse(cadence.begin(at: 100, fps: 30))
        XCTAssertFalse(cadence.begin(at: .nan, fps: 30))
        XCTAssertTrue(cadence.begin(at: 100.034, fps: 30))
        XCTAssertFalse(cadence.begin(at: .infinity, fps: 30))
    }
}
