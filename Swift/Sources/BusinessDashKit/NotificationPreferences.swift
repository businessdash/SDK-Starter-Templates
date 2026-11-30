import Foundation

// MARK: - Notification preferences
//
// Two settings, both stored per customer per business:
//
// - `notificationPreferences()`: the customer portal's matrix. For each
//   category (marketing, billing, …), which channels (email, SMS, push,
//   in-app) are on. The categories and channels come back with it, so a
//   screen never hardcodes either; both grow on the server.
// - `shippingNotificationPreferences()`: order and shipping updates (shipped,
//   out for delivery, delivered, a delivery problem, a return label). Which
//   events go by in-app, email, SMS or webhook, and the email address, phone
//   number and webhook they go to. A new address or number stays inert until
//   the customer verifies it with `startVerification` / `confirmVerification`.

/// One category's channels in the customer portal matrix.
public struct NotificationChannels: Codable, Sendable, Equatable {
    public var email: Bool
    public var sms: Bool
    public var push: Bool
    public var inApp: Bool

    public init(email: Bool, sms: Bool, push: Bool, inApp: Bool) {
        self.email = email
        self.sms = sms
        self.push = push
        self.inApp = inApp
    }

    enum CodingKeys: String, CodingKey {
        case email, sms, push
        case inApp = "in_app"
    }
}

public struct NotificationCategory: Decodable, Sendable {
    public let id: String
    public let label: String
    public let description: String
    public let defaults: NotificationChannels
    /// Channels the customer can't turn off here, e.g. `["email": true]` for
    /// receipts. Saving `false` for one of them is ignored by the server.
    public let required: [String: Bool]?
}

public struct NotificationPreferences: Decodable, Sendable {
    /// Category id → its channels, with the defaults already filled in.
    public let preferences: [String: NotificationChannels]
    public let categories: [NotificationCategory]
    /// `"email"`, `"sms"`, `"push"`, `"in_app"` today; may grow.
    public let channels: [String]
}

/// Order and shipping update settings for the signed-in customer.
public struct ShippingNotificationPreferences: Decodable, Sendable {
    /// False until the customer saves something. The event maps are empty
    /// then, and the business's defaults apply (SMS and webhook start off).
    public let exists: Bool
    /// Event → on/off. Events: `order.shipped`, `order.out_for_delivery`,
    /// `order.delivered`, `order.exception`, `order.return_label_created`.
    public let inAppEvents: [String: Bool]
    public let emailEvents: [String: Bool]
    public let smsEvents: [String: Bool]
    public let webhookEvents: [String: Bool]
    public let emailAddress: String?
    public let phoneNumber: String?
    public let webhookUrl: String?
    /// The secret itself is never sent back.
    public let webhookHasSigningSecret: Bool
    public let emailVerified: Bool
    /// Texts go out only once this is true.
    public let phoneVerified: Bool
}

/// A sparse change to `ShippingNotificationPreferences`. Leave a field `nil`
/// to keep what's saved; event maps merge key by key.
public struct ShippingNotificationPreferencesUpdate: Encodable, Sendable {
    /// For the address, number, URL and secret: set a new value, or clear it.
    public enum Value: Sendable, Equatable {
        case set(String)
        case clear
    }

    public var inAppEvents: [String: Bool]?
    public var emailEvents: [String: Bool]?
    public var smsEvents: [String: Bool]?
    public var webhookEvents: [String: Bool]?
    public var emailAddress: Value?
    /// A new number has to be verified (`startPhoneVerification`) before
    /// texts go to it.
    public var phoneNumber: Value?
    public var webhookUrl: Value?
    /// 16 to 128 characters. Signs each webhook as `X-BD-Signature`.
    public var webhookSigningSecret: Value?

    public init(
        inAppEvents: [String: Bool]? = nil,
        emailEvents: [String: Bool]? = nil,
        smsEvents: [String: Bool]? = nil,
        webhookEvents: [String: Bool]? = nil,
        emailAddress: Value? = nil,
        phoneNumber: Value? = nil,
        webhookUrl: Value? = nil,
        webhookSigningSecret: Value? = nil
    ) {
        self.inAppEvents = inAppEvents
        self.emailEvents = emailEvents
        self.smsEvents = smsEvents
        self.webhookEvents = webhookEvents
        self.emailAddress = emailAddress
        self.phoneNumber = phoneNumber
        self.webhookUrl = webhookUrl
        self.webhookSigningSecret = webhookSigningSecret
    }

    enum CodingKeys: String, CodingKey {
        case inAppEvents, emailEvents, smsEvents, webhookEvents
        case emailAddress, phoneNumber, webhookUrl, webhookSigningSecret
    }

    // Written by hand: synthesized encoding drops nil, and the server needs an
    // explicit `null` to clear a field. `nil` here means "leave it".
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encodeIfPresent(inAppEvents, forKey: .inAppEvents)
        try container.encodeIfPresent(emailEvents, forKey: .emailEvents)
        try container.encodeIfPresent(smsEvents, forKey: .smsEvents)
        try container.encodeIfPresent(webhookEvents, forKey: .webhookEvents)
        for (value, key) in [
            (emailAddress, CodingKeys.emailAddress),
            (phoneNumber, .phoneNumber),
            (webhookUrl, .webhookUrl),
            (webhookSigningSecret, .webhookSigningSecret),
        ] {
            switch value {
            case nil: continue
            case let .set(string): try container.encode(string, forKey: key)
            case .clear: try container.encodeNil(forKey: key)
            }
        }
    }
}

public struct ShippingNotificationPreferencesSaved: Decodable, Sendable {
    public let ok: Bool
}

extension PortalResource {
    // MARK: Customer portal matrix

    public func notificationPreferences() async throws -> NotificationPreferences {
        try await client.get("customer-portal/notification-preferences", headers: headers)
    }

    /// Sparse: `["marketing": ["sms": false]]` flips only that. Channel keys
    /// are `email`, `sms`, `push`, `in_app`. Returns the MERGED matrix; render
    /// that, not what you sent.
    @discardableResult
    public func updateNotificationPreferences(
        _ changes: [String: [String: Bool]]
    ) async throws -> NotificationPreferences {
        try await client.post(
            "customer-portal/notification-preferences",
            body: ["preferences": changes],
            headers: headers
        )
    }

    // MARK: Order and shipping updates

    /// Always this site's business, whatever `organizationID` the portal was
    /// opened with.
    public func shippingNotificationPreferences() async throws -> ShippingNotificationPreferences {
        try await client.get("notifications/preferences", headers: headers)
    }

    @discardableResult
    public func updateShippingNotificationPreferences(
        _ update: ShippingNotificationPreferencesUpdate
    ) async throws -> ShippingNotificationPreferencesSaved {
        try await client.patch("notifications/preferences", body: update, headers: headers)
    }

    // MARK: Verifying an address or number

    /// Send a verification link (`kind: "email"`, 15 minutes) or a 6-digit
    /// code by text (`kind: "phone"`, 5 minutes) to `destination`.
    public func startVerification(kind: String, destination: String) async throws -> StartVerificationResponse {
        try await client.post(
            "notifications/preferences/verify",
            body: ["kind": kind, "destination": destination],
            headers: headers
        )
    }

    public func startEmailVerification(_ destination: String) async throws -> StartVerificationResponse {
        try await startVerification(kind: "email", destination: destination)
    }

    public func startPhoneVerification(_ destination: String) async throws -> StartVerificationResponse {
        try await startVerification(kind: "phone", destination: destination)
    }

    /// The token from the email link, or the code from the text. Only the
    /// token: the server knows which destination it was issued for.
    public func confirmVerification(token: String) async throws -> ConfirmVerificationResponse {
        try await client.post(
            "notifications/preferences/verify/confirm",
            body: ["token": token],
            headers: headers
        )
    }
}
