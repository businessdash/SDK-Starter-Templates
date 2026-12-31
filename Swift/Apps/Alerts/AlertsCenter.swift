import BusinessDashKit
import Foundation
#if os(watchOS)
import WatchKit
#else
import UIKit
#endif

/// The one `AlertsModel` of the app: the screens, the notifications and the
/// background work share it.
@MainActor
enum AlertsCenter {
    private static let loading = Task { @MainActor in
        let session = await DeviceAccount.restored()
        #if os(watchOS)
        let name = WKInterfaceDevice.current().name
        #else
        let name = UIDevice.current.name
        #endif
        return AlertsModel(
            client: BdConfiguration.fromInfoPlist()?.client, session: session, box: AnswerBox(), deviceName: name
        )
    }

    static func model() async -> AlertsModel { await loading.value }
}

/// Who this device is signed in as: the token in the Keychain, and a copy to read at once.
@MainActor
final class DeviceAccount: AlertsSession {
    private(set) var token: String?
    private(set) var userID: String?
    private let store = BdSessionStore()
    private var writing: Task<Void, Never>?
    private static let userKey = "bd.device-user"

    static func restored() async -> DeviceAccount {
        let account = DeviceAccount()
        // The Keychain outlives a deleted app and this doesn't: put back on the
        // device, the app asks for a code again.
        guard let userID = UserDefaults.standard.string(forKey: userKey) else { return account }
        account.token = await account.store.sessionToken()
        account.userID = userID
        return account
    }

    func save(token: String, userID: String) {
        (self.token, self.userID) = (token, userID)
        UserDefaults.standard.set(userID, forKey: Self.userKey)
        write { await $0.setSessionToken(token) }
    }

    func clear() {
        (token, userID) = (nil, nil)
        UserDefaults.standard.removeObject(forKey: Self.userKey)
        write { await $0.clearSessionToken() }
    }

    /// One after the other, so signing out never lands before the sign-in it ends.
    private func write(_ change: @escaping @Sendable (BdSessionStore) async -> Void) {
        writing = Task { [writing, store] in
            await writing?.value
            await change(store)
        }
    }
}
