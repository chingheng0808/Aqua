import XCTest
@testable import WallpaperCore

final class EnergyTests: XCTestCase {
    func testTwoFrameSubmissionsDoNotExceedPresentationBudget() {
        for fps in [15, 24, 30, 60] {
            var schedule = FrameSchedule()
            var count = 0
            for tick in stride(from: UInt64(0), to: 4_000_000_000, by: 100_000) {
                if schedule.begin(at: tick, fps: fps, framesPerTick: 2) { count += 2 }
            }
            XCTAssertEqual(count, fps * 4)
            XCTAssertTrue(schedule.begin(at: 100_000_000_000, fps: fps, framesPerTick: 2))
            XCTAssertFalse(schedule.begin(at: 100_000_000_001, fps: fps, framesPerTick: 2))
        }
    }
    func testAutomaticQualityHysteresisAndInvalidMetrics() {
        var quality = AdaptiveQuality()
        XCTAssertEqual(quality.observe(gpuMilliseconds: 3, fps: 30, now: 1), "low")
        XCTAssertNil(quality.observe(gpuMilliseconds: 0.1, fps: 30, now: 2))
        XCTAssertEqual(quality.observe(gpuMilliseconds: 0.1, fps: 30, now: 32), "medium")
        XCTAssertNil(quality.observe(gpuMilliseconds: .nan, fps: 30, now: 100))
        XCTAssertEqual(quality.observe(gpuMilliseconds: 0.1, fps: 30, now: 100), "high")
    }
    func testHardFrameCeilingForEverySupportedRate() {
        for fps in [15, 24, 30, 60] {
            var schedule = FrameSchedule()
            var previous: UInt64?
            var count = 0
            for now in stride(from: UInt64(0), to: 1_000_000_000, by: 1_000_000) {
                if schedule.begin(at: now, fps: fps) {
                    if let previous { XCTAssertGreaterThanOrEqual(now-previous, FrameSchedule.interval(fps: fps)) }
                    previous = now
                    count += 1
                }
            }
            XCTAssertLessThanOrEqual(count, fps)
        }
    }

    func testNoCatchUpOrResumeBurstAndRateChange() {
        var schedule = FrameSchedule()
        XCTAssertTrue(schedule.begin(at: 0, fps: 30))
        XCTAssertFalse(schedule.begin(at: 1, fps: 30))
        XCTAssertTrue(schedule.begin(at: 10_000_000_000, fps: 30))
        XCTAssertFalse(schedule.begin(at: 10_000_000_001, fps: 30))
        XCTAssertEqual(schedule.deadline(now: 10_000_000_001, fps: 15), 10_066_666_666)
        XCTAssertFalse(schedule.begin(at: 9_000_000_000, fps: 30))
    }

    func testSystemPausePrecedesReductionAndSettingsCanDisableOptionalConditions() {
        var settings = WallpaperSettings()
        settings.enabled = true
        var input = EnergyInputs()
        XCTAssertEqual(EnergyPolicy.fps(settings: settings, input: input), 30)
        input.battery = true
        XCTAssertEqual(EnergyPolicy.fps(settings: settings, input: input), 15)
        input.systemPaused = true
        XCTAssertNil(EnergyPolicy.fps(settings: settings, input: input))
        input.systemPaused = false
        input.fullscreen = true
        XCTAssertNil(EnergyPolicy.fps(settings: settings, input: input))
        settings.pauseFullscreen = false
        settings.reduceOnBattery = false
        XCTAssertEqual(EnergyPolicy.fps(settings: settings, input: input), 30)
        input.occluded = true
        XCTAssertNil(EnergyPolicy.fps(settings: settings, input: input))
        settings.pauseOccluded = false
        input.idleSeconds = 121
        XCTAssertEqual(EnergyPolicy.fps(settings: settings, input: input), 15)
        settings.reduceWhenIdle = false
        XCTAssertEqual(EnergyPolicy.fps(settings: settings, input: input), 30)
        settings.enabled = false
        XCTAssertNil(EnergyPolicy.fps(settings: settings, input: input))
    }
}
