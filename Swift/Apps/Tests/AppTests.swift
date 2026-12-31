import Foundation
import Testing

/// Runs inside the app, so it sees what the app sees. The screens and the data
/// layer have their own tests in Tests/, which `swift test` runs.
struct AppTests {
    @Test func theKeysSettingsReachTheApp() {
        let info = Bundle.main.infoDictionary ?? [:]
        #expect(info["BDHost"] as? String != nil)
        #expect(info["BDPublishableKey"] as? String != nil)
        #expect(info["BDSiteID"] as? String != nil)
    }

    /// A secret key in an app can be read by anyone who has the app.
    @Test func noSecretKeyIsInTheApp() {
        let key = Bundle.main.infoDictionary?["BDPublishableKey"] as? String ?? ""
        #expect(!key.hasPrefix("bd_"))
    }
}
