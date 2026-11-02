import XCTest
@testable import WallpaperCore

final class TapTests: XCTestCase {
    func testGlassVariantsAreBoundedDistinctAndFinite() {
        let first = GlassKnock.samples(variant: 0)
        let second = GlassKnock.samples(variant: 1)
        XCTAssertEqual(first.count, 3087)
        XCTAssertEqual(first[0], 0)
        XCTAssertNotEqual(first, second)
        XCTAssertTrue(first.allSatisfy { $0.isFinite && abs($0) < 1 })
    }
    func testCooldownDiminishingAndRecovery() {
        var limiter = TapLimiter()
        XCTAssertEqual(limiter.accept(at: 0), 1)
        XCTAssertNil(limiter.accept(at: 0.1))
        let second = limiter.accept(at: 0.25)!
        XCTAssertLessThan(second, 1)
        for step in 2..<100 { _ = limiter.accept(at: Double(step) * 0.25) }
        let diminished = limiter.accept(at: 25)!
        XCTAssertGreaterThanOrEqual(diminished, 0.15)
        XCTAssertLessThan(diminished, second)
        XCTAssertEqual(limiter.accept(at: 100), 1)
        XCTAssertNil(limiter.accept(at: .nan))
        XCTAssertNil(limiter.accept(at: 99))
    }

    func testPoolStaysBoundedAndEffectsExpire() {
        var pool = TapEffectPool()
        for index in 0..<10_000 { pool.insert(x: 0.5, y: 0.5, time: Float(index) * 0.25, strength: 1) }
        XCTAssertEqual(pool.entries.count, 8)
        XCTAssertTrue(pool.isActive(at: 2500))
        XCTAssertFalse(pool.isActive(at: 2502))
        let previous = pool.entries
        pool.insert(x: -.infinity, y: 0.5, time: 3000, strength: 1)
        XCTAssertEqual(pool.entries, previous)
    }

    func testRapidClickRateNeverExceedsFourPerSecond() {
        var limiter = TapLimiter()
        var accepted = 0
        for index in 0..<30_000 {
            if limiter.accept(at: Double(index) / 1000) != nil { accepted += 1 }
        }
        XCTAssertLessThanOrEqual(accepted, 120)
    }
}
