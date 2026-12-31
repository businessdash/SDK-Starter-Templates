import Foundation

/// A beta, early access list or waitlist the business runs from its dashboard.
public struct AccessProgram: Codable, Sendable, Equatable {
    public struct Role: Codable, Sendable, Equatable, Identifiable {
        public let key: String
        public let label: String

        public var id: String { key }
    }

    public let key: String
    /// "beta", "early_access" or "waitlist".
    public let kind: String
    public let name: String
    public let description: String?
    /// Taking new requests. A closed program still answers who's in.
    public let isOpen: Bool
    /// What a person can join as, such as tester or reviewer.
    public let roles: [Role]
}

/// Where the signed-in customer stands in a program.
public struct AccessStanding: Codable, Sendable, Equatable {
    /// Where to go once they're in. Sent only when they're approved.
    public struct Links: Codable, Sendable, Equatable {
        public let testflight: URL?
        public let googlePlay: URL?
        /// A free Google group's join page. Google Play lets testers in
        /// through it, so it comes before `googlePlay`.
        public let googleGroup: URL?
        public let web: URL?
        public let discord: URL?
    }

    /// "none" until they apply, then "pending", "approved" or "declined".
    public let status: String
    public let role: String?
    public let appliedAt: String?
    public let links: Links?

    public var isApproved: Bool { status == "approved" }
}

public struct AccessAnswer: Codable, Sendable, Equatable {
    public let program: AccessProgram
    /// Nil when nobody is signed in.
    public let standing: AccessStanding?

    /// Signed in, taking requests, and not already asked or in.
    public var canApply: Bool { program.isOpen && standing?.status == "none" }
}

/// Beta sign-up: read a program, and ask to join it.
///
/// ```swift
/// let beta = BdAccess(client: client)
/// let answer = try await beta.program("my-beta", token: sessionToken)
/// if answer.canApply {
///     try await beta.apply(to: "my-beta", as: "tester", token: sessionToken)
/// }
/// ```
///
/// Reading works signed out. Applying needs the customer's session, so show
/// the sign-in screen (`BdSignInView`) first.
public struct BdAccess: Sendable {
    let client: BdClient

    public init(client: BdClient) {
        self.client = client
    }

    /// The program and where the customer stands. A session that has expired
    /// reads as signed out.
    public func program(_ key: String, token: String? = nil) async throws -> AccessAnswer {
        let path = "auth/access/\(Self.segment(key))"
        guard let token, !token.isEmpty else { return try await client.get(path) }
        do {
            return try await client.get(path, headers: ["x-bd-session": token])
        } catch BdError.http(status: 401, _, _, code: "session_token_invalid") {
            return try await client.get(path)
        }
    }

    /// Ask to join. Asking twice is harmless: it answers with the first request.
    ///
    /// Throws `BdError.http(status: 401, …)` when the session has expired:
    /// sign in again, then apply.
    /// - Parameters:
    ///   - role: a role's key; the program's first when nil.
    ///   - note: what they want to tell the business.
    @discardableResult
    public func apply(
        to key: String,
        as role: String? = nil,
        note: String? = nil,
        device: String? = nil,
        source: String? = Self.platform,
        locale: String? = Locale.current.identifier(.bcp47),
        token: String
    ) async throws -> AccessAnswer {
        struct Body: Encodable, Sendable {
            let role, note, device, source, locale: String?
        }
        return try await client.post(
            "auth/access/\(Self.segment(key))",
            body: Body(role: role, note: note, device: device, source: source, locale: locale),
            headers: ["x-bd-session": token]
        )
    }

    /// Where this app runs, for the business's list of requests.
    public static var platform: String {
        #if os(iOS)
        "ios"
        #elseif os(macOS)
        "macos"
        #elseif os(visionOS)
        "visionos"
        #elseif os(tvOS)
        "tvos"
        #elseif os(watchOS)
        "watchos"
        #else
        "swift"
        #endif
    }

    /// One path segment, whatever the key holds.
    private static func segment(_ key: String) -> String {
        key.addingPercentEncoding(withAllowedCharacters: .alphanumerics.union(.init(charactersIn: "-_"))) ?? key
    }
}
