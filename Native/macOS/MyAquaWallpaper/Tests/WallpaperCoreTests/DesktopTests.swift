import XCTest
@testable import WallpaperCore

final class DesktopTests: XCTestCase {
    func testDraggedBackToOriginNeverBecomesAClick() {
        var recognizer = DesktopClickRecognizer()
        let point = DesktopClick(screenId: "main", x: 20, y: 30, timestamp: 1)
        recognizer.press(point, clickCount: 1)
        recognizer.dragged()
        XCTAssertNil(recognizer.release(.init(screenId: "main", x: 20, y: 30, timestamp: 1.1), clickCount: 1))
        recognizer.press(point, clickCount: 1)
        XCTAssertEqual(recognizer.release(.init(screenId: "main", x: 20, y: 30, timestamp: 1.1), clickCount: 1), point)
    }

    func testSingleClickWaitsForDoubleClickIntervalAndCanOnlyFireOnce() {
        var confirmation = DesktopSingleClickConfirmation()
        let point = DesktopClick(screenId: "main", x: 1, y: 2, timestamp: 1)
        XCTAssertTrue(confirmation.arm(point, releasedAt: 1.1, interval: 0.5))
        XCTAssertNil(confirmation.take(at: 1.59))
        XCTAssertEqual(confirmation.take(at: 1.61), point)
        XCTAssertNil(confirmation.take(at: 5))
        XCTAssertTrue(confirmation.arm(point, releasedAt: 1.1, interval: 0.5))
        confirmation.cancel() // 第二次按下／拖曳／暫停都走同一取消介面。
        XCTAssertNil(confirmation.take(at: 5))
        XCTAssertFalse(confirmation.arm(point, releasedAt: .infinity, interval: 0.5))
        XCTAssertFalse(confirmation.arm(point, releasedAt: 1.1, interval: -.infinity))
        XCTAssertFalse(confirmation.arm(point, releasedAt: 0.9, interval: 0.5))
    }

    func testDoubleClickAndRepeatedReplacementNeverLeakFirstClick() {
        var recognizer = DesktopClickRecognizer()
        var confirmation = DesktopSingleClickConfirmation()
        let point = DesktopClick(screenId: "main", x: 1, y: 2, timestamp: 1)
        recognizer.press(point, clickCount: 1)
        let first = recognizer.release(.init(screenId: "main", x: 1, y: 2, timestamp: 1.1), clickCount: 1)!
        XCTAssertTrue(confirmation.arm(first, releasedAt: 1.1, interval: 0.5))
        confirmation.cancel()
        recognizer.press(.init(screenId: "main", x: 1, y: 2, timestamp: 1.2), clickCount: 2)
        XCTAssertNil(recognizer.release(.init(screenId: "main", x: 1, y: 2, timestamp: 1.3), clickCount: 2))
        XCTAssertNil(confirmation.take(at: 3))
        for i in 0..<10_000 {
            XCTAssertTrue(confirmation.arm(point, releasedAt: Double(i) + 2, interval: 0.5))
        }
        XCTAssertEqual(confirmation.take(at: 20_000), point)
        XCTAssertNil(confirmation.take(at: 20_001))
    }
    func testRetinaAndNegativeOriginCoordinates() {
        let primary = DesktopScreen(id: "main", x: 0, y: 0, width: 1920, height: 1080, scale: 2)
        let left = DesktopScreen(id: "left", x: -1280, y: -200, width: 1280, height: 1024, scale: 1)
        XCTAssertEqual(primary.localPoint(quartz: .init(x: 100, y: 50), primaryTop: 1080), .init(x: 100, y: 50))
        let local = left.localPoint(quartz: .init(x: -1200, y: 300), primaryTop: 1080)
        XCTAssertEqual(local, .init(x: 80, y: 44))
        XCTAssertEqual(left.drawablePoint(local: local!), .init(x: 80, y: 44))
        XCTAssertEqual(primary.drawablePoint(local: .init(x: 100, y: 50)), .init(x: 200, y: 100))
    }

    func testScreenAbovePrimaryAndBoundaries() {
        let upper = DesktopScreen(id: "upper", x: 100, y: 1080, width: 1920, height: 1080, scale: 2)
        XCTAssertEqual(upper.localPoint(quartz: .init(x: 200, y: -100), primaryTop: 1080), .init(x: 100, y: 980))
        XCTAssertNil(upper.localPoint(quartz: .init(x: 2020, y: -100), primaryTop: 1080))
        XCTAssertNil(upper.localPoint(quartz: .init(x: .nan, y: 0), primaryTop: 1080))
    }

    func testClickDragLongPressAndMultipleClicks() {
        var recognizer = DesktopClickRecognizer()
        func click(_ x: Double = 10, _ time: Double = 1, _ screen: String = "main") -> DesktopClick {
            .init(screenId: screen, x: x, y: 20, timestamp: time)
        }
        recognizer.press(click(), clickCount: 1)
        XCTAssertEqual(recognizer.release(click(12, 1.1), clickCount: 1), click())
        XCTAssertNil(recognizer.release(click(12, 1.2), clickCount: 1))
        recognizer.press(click(), clickCount: 1)
        XCTAssertNil(recognizer.release(click(100, 1.1), clickCount: 1))
        recognizer.press(click(), clickCount: 1)
        XCTAssertNil(recognizer.release(click(10, 2), clickCount: 1))
        recognizer.press(click(), clickCount: 2)
        XCTAssertNil(recognizer.release(click(10, 1.1), clickCount: 2))
        recognizer.press(click(), clickCount: 1)
        XCTAssertNil(recognizer.release(click(10, 1.1, "other"), clickCount: 1))
    }

    func testCancelAndInvalidTime() {
        var recognizer = DesktopClickRecognizer()
        let click = DesktopClick(screenId: "main", x: 1, y: 1, timestamp: 2)
        recognizer.press(click, clickCount: 1)
        recognizer.reset()
        XCTAssertNil(recognizer.release(click, clickCount: 1))
        recognizer.press(click, clickCount: 1)
        XCTAssertNil(recognizer.release(.init(screenId: "main", x: 1, y: 1, timestamp: 1), clickCount: 1))
    }

    func testSingleInstanceAndRelease() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let first = try SingleInstanceLock(directory: folder)
        XCTAssertThrowsError(try SingleInstanceLock(directory: folder)) {
            guard case SingleInstanceLock.Failure.alreadyRunning = $0 else { return XCTFail("應回報已在執行") }
        }
        first.release()
        first.release()
        let next = try SingleInstanceLock(directory: folder)
        next.release()
    }

    func testLockRejectsSymbolicLink() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        try FileManager.default.createSymbolicLink(atPath: folder.appendingPathComponent("instance.lock").path,
                                                withDestinationPath: "/dev/null")
        XCTAssertThrowsError(try SingleInstanceLock(directory: folder))
    }
}
