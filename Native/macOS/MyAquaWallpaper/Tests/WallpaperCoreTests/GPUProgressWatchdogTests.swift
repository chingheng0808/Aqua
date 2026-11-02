import XCTest
@testable import WallpaperCore

final class GPUProgressWatchdogTests: XCTestCase {
    func testSubmittedWorkMustStopMakingProgressForFiveSeconds() {
        var watchdog = GPUProgressWatchdog()
        for second in 0..<5 { XCTAssertFalse(watchdog.isStalled(completed: 0, pending: 1, active: true, now: Double(second))) }
        XCTAssertTrue(watchdog.isStalled(completed: 0, pending: 1, active: true, now: 5))
    }

    func testOccludedWithoutDrawablesAndNormalCompletionsDoNotFail() {
        var watchdog = GPUProgressWatchdog()
        for second in 0..<30 { XCTAssertFalse(watchdog.isStalled(completed: second, pending: 1, active: true, now: Double(second))) }
        XCTAssertFalse(watchdog.isStalled(completed: 30, pending: 0, active: true, now: 1000))
        XCTAssertFalse(watchdog.isStalled(completed: 30, pending: 1, active: true, now: 2000))
    }

    func testSleepPauseAndLongSchedulingGapsGetFreshGracePeriod() {
        var watchdog = GPUProgressWatchdog()
        XCTAssertFalse(watchdog.isStalled(completed: 0, pending: 1, active: true, now: 0))
        XCTAssertFalse(watchdog.isStalled(completed: 0, pending: 1, active: true, now: 1000))
        XCTAssertFalse(watchdog.isStalled(completed: 0, pending: 1, active: false, now: 1001))
        for second in 2000..<2005 { XCTAssertFalse(watchdog.isStalled(completed: 0, pending: 1, active: true, now: Double(second))) }
        XCTAssertTrue(watchdog.isStalled(completed: 0, pending: 1, active: true, now: 2005))
        XCTAssertFalse(watchdog.isStalled(completed: 0, pending: 1, active: true, now: .nan))
    }
}
