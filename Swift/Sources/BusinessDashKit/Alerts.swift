import Foundation

/// Something new for the signed-in customer: a row in a table you chose to
/// tell them about. Set it up on the table, in the dashboard: Alerts > In your
/// app.
public struct CustomerAlert: Codable, Sendable, Identifiable, Hashable {
    /// The table the row was added to.
    public struct Object: Codable, Sendable, Hashable {
        public let name: String
        public let label: String?
        public let universalIdentifier: String?
    }

    public let id: String
    public let title: String
    public let body: String?
    public let object: Object
    /// The new row. Nil when the alert counts several.
    public let recordId: String?
    /// Rows added within the hour are one alert.
    public let rows: Int?
    public let read: Bool?
    /// When it last changed, as ISO 8601.
    public let updatedAt: String?

    /// An alert that gained a row since is new again.
    public var seenKey: String { "\(id)@\(updatedAt ?? "")" }
}

public struct CustomerAlerts: Decodable, Sendable {
    public let alerts: [CustomerAlert]
    public let unread: Int
    /// Pass as `before` for older ones.
    public let next: String?
}

/// A watch or TV waiting to be let in. Show `shownCode`; keep `deviceCode` to yourself.
public struct DeviceSignIn: Decodable, Sendable {
    public let deviceCode: String
    public let userCode: String
    /// Seconds between two polls.
    public let interval: Int

    /// "ABCD-EFGH".
    public var shownCode: String { "\(userCode.prefix(4))-\(userCode.dropFirst(4))" }
}

public struct DeviceSession: Decodable, Sendable {
    public let sessionToken: String
    public let user: TenantUser
}

/// What is asking to be signed in, to check before saying yes.
public struct WaitingDevice: Decodable, Sendable, Equatable {
    public let userCode: String
    public let deviceName: String?
}

extension BdClient {
    /// The signed-in customer's alerts, newest first.
    public func alerts(
        sessionToken: String, unreadOnly: Bool = false, limit: Int? = nil, before: String? = nil
    ) async throws -> CustomerAlerts {
        try await get(
            "auth/customer/alerts",
            query: ["unread": unreadOnly ? "1" : nil, "limit": limit.map(String.init), "before": before],
            headers: ["x-bd-session": sessionToken]
        )
    }

    /// Marks these alerts read, on every device the customer has.
    public func markAlertsRead(_ ids: [String], sessionToken: String) async throws {
        let _: JSONValue = try await post(
            "auth/customer/alerts/read", body: ["ids": ids], headers: ["x-bd-session": sessionToken]
        )
    }

    /// Asks to be signed in from a phone that already is. Good for ten minutes.
    public func startDeviceSignIn(deviceName: String) async throws -> DeviceSignIn {
        try await post("auth/customer/device/start", body: ["deviceName": deviceName])
    }

    /// The session, once somebody has approved the code; nil while they
    /// haven't. Throws a `BdError` with the code `code_expired` or `denied`
    /// when they won't.
    public func pollDeviceSignIn(deviceCode: String) async throws -> DeviceSession? {
        struct Answer: Decodable, Sendable { let session: DeviceSession? }
        let answer: Answer = try await post("auth/customer/device/poll", body: ["deviceCode": deviceCode])
        return answer.session
    }

    /// On the phone: the device showing `code`. The portal's rules apply, so
    /// the client needs an `origin`.
    public func waitingDevice(code: String, sessionToken: String) async throws -> WaitingDevice {
        try await get(
            "customer-portal/device-sign-in", query: ["code": code], headers: ["X-BD-Session-Token": sessionToken]
        )
    }

    /// On the phone: lets the device in as this customer, or turns it away.
    public func answerWaitingDevice(userCode: String, approve: Bool, sessionToken: String) async throws {
        struct Body: Encodable, Sendable { let userCode: String; let approve: Bool }
        let _: JSONValue = try await post(
            "customer-portal/device-sign-in/approve",
            body: Body(userCode: userCode, approve: approve),
            headers: ["X-BD-Session-Token": sessionToken]
        )
    }
}
