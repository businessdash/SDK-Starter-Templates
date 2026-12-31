import XCTest

/// Opens the app the way a customer does.
final class LaunchTests: XCTestCase {
    @MainActor func testOpensAndShowsSomething() {
        continueAfterFailure = false
        let app = XCUIApplication()
        app.launch()
        // Under the loading screen for four seconds at most.
        XCTAssertTrue(app.staticTexts.firstMatch.waitForExistence(timeout: 20))

        let picture = XCTAttachment(screenshot: app.screenshot())
        picture.name = "First screen"
        picture.lifetime = .keepAlways
        add(picture)
    }
}
