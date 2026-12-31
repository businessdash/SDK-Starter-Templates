import Foundation

/// Transport for the BD Package API.
///
/// ## The token rule
///
/// A native app **holds its credential in the artifact**. `strings` on an
/// `.ipa` finds anything you ship, so `BdClient` only accepts a
/// **publishable** `pk_…` token — origin-locked and rate-limited by the
/// platform. `init` traps on any other key rather than letting a secret ride
/// to the App Store. (Secret keys start with `bd_`; the check is "is it a
/// `pk_` token", never "is it some secret prefix", so no format slips past.)
///
/// That is less limiting than it sounds. The publishable scope set covers the
/// entire customer-facing surface: storefront, cart, checkout, blog, marketing
/// content, chat, forms, **the whole customer portal**, sign-in, custom-object
/// reads, and careers. Only operator/admin writes need a secret key, and a
/// customer app never makes those. If you do need one, put it behind a server
/// you control and point the app at that.
///
/// ## Concurrency
///
/// `Sendable` value type. It holds no mutable state, so every screen can keep
/// its own copy or share one freely across actors.
public struct BdClient: Sendable {
    let baseURL: URL
    let apiKey: String
    public let siteID: String
    /// Sent as `Origin` on every request. The customer portal answers only
    /// requests from one of the business's verified domains, and a native app
    /// has no page to send one from — so it names one here.
    let origin: String?
    let transport: any BdTransport

    /// - Parameters:
    ///   - host: BD app origin, e.g. `https://businessdash.us`. The client
    ///     appends `/api/package/v1` itself.
    ///   - publishableKey: a `pk_…` token, or empty before the app has one.
    ///     Anything else (a `bd_…` secret key) is a programmer error and traps.
    ///   - siteID: the site UUID this app renders. Empty for an app that
    ///     only uses the customer portal and sign-in.
    ///   - origin: one of the business's verified domains, e.g.
    ///     `https://example.com`, sent as `Origin`. The customer portal needs
    ///     it; nil sends none.
    public init(
        host: URL,
        publishableKey: String,
        siteID: String,
        origin: String? = nil,
        transport: (any BdTransport)? = nil
    ) {
        let key = publishableKey.trimmingCharacters(in: .whitespacesAndNewlines)
        precondition(
            key.isEmpty || key.hasPrefix("pk_"),
            """
            BdClient takes a publishable pk_ token only. A native app ships its \
            credential inside the binary, where `strings` finds it — never put \
            a secret key there; route anything that genuinely needs one through \
            a server you control.
            """
        )

        self.baseURL = host.appendingPathComponent("api/package/v1")
        self.apiKey = publishableKey
        self.siteID = siteID
        self.origin = origin.flatMap { $0.isEmpty ? nil : $0 }
        self.transport = transport ?? URLSessionTransport()
    }

    // MARK: - Requests

    public func get<Response: Decodable & Sendable>(
        _ path: String,
        query: [String: String?] = [:],
        as type: Response.Type = Response.self,
        headers: [String: String] = [:]
    ) async throws -> Response {
        try await send(method: "GET", path: path, query: query, body: nil, headers: headers)
    }

    public func post<Body: Encodable & Sendable, Response: Decodable & Sendable>(
        _ path: String,
        body: Body,
        as type: Response.Type = Response.self,
        headers: [String: String] = [:]
    ) async throws -> Response {
        let data = try JSONEncoder.bd.encode(body)
        return try await send(method: "POST", path: path, query: [:], body: data, headers: headers)
    }

    public func post<Response: Decodable & Sendable>(
        _ path: String,
        as type: Response.Type = Response.self,
        headers: [String: String] = [:]
    ) async throws -> Response {
        try await send(method: "POST", path: path, query: [:], body: Data("{}".utf8), headers: headers)
    }

    public func patch<Body: Encodable & Sendable, Response: Decodable & Sendable>(
        _ path: String,
        body: Body,
        as type: Response.Type = Response.self,
        headers: [String: String] = [:]
    ) async throws -> Response {
        let data = try JSONEncoder.bd.encode(body)
        return try await send(method: "PATCH", path: path, query: [:], body: data, headers: headers)
    }

    public func delete<Response: Decodable & Sendable>(
        _ path: String,
        as type: Response.Type = Response.self,
        headers: [String: String] = [:]
    ) async throws -> Response {
        try await send(method: "DELETE", path: path, query: [:], body: nil, headers: headers)
    }

    /// Path prefix for every site-scoped route.
    func sitePath(_ suffix: String) -> String {
        "sites/\(Self.escape(siteID))/\(suffix)"
    }

    static func escape(_ value: String) -> String {
        value.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? value
    }

    // MARK: - Internals

    // Internal, not private: BdAPI.swift sends every generated call through it.
    func send<Response: Decodable & Sendable>(
        method: String,
        path: String,
        query: [String: String?],
        body: Data?,
        headers: [String: String]
    ) async throws -> Response {
        var components = URLComponents(
            url: baseURL.appendingPathComponent(path),
            resolvingAgainstBaseURL: false
        )

        let items = query.compactMap { key, value in
            value.map { URLQueryItem(name: key, value: $0) }
        }
        if !items.isEmpty {
            components?.queryItems = items.sorted { $0.name < $1.name }
        }

        guard let url = components?.url else {
            throw BdError.configuration("Could not build a URL for \(path).")
        }

        var request = URLRequest(url: url)
        request.httpMethod = method
        request.httpBody = body
        request.setValue("Bearer \(apiKey)", forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        // Says what this is, so Business Dash can tell the app from an old
        // JavaScript SDK when it checks for security updates.
        request.setValue("swift/1", forHTTPHeaderField: "X-BD-Client")
        if let origin {
            request.setValue(origin, forHTTPHeaderField: "Origin")
        }
        if body != nil {
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        for (name, value) in headers {
            request.setValue(value, forHTTPHeaderField: name)
        }

        let data: Data
        let status: Int
        do {
            (data, status) = try await transport.send(request)
        } catch {
            throw BdError.transport(underlying: error)
        }

        // The gate is checked BEFORE the status code, on purpose: reads signal
        // it with a 200 and a body flag, so a status-first check would let an
        // empty screen through as success.
        if let gate = try? JSONDecoder.bd.decode(AccessGateBody.self, from: data), !gate.available {
            throw BdError.accessRejected(
                reason: AccessRejectionReason(rawValue: gate.reason) ?? .planRequired,
                upgradeURL: gate.upgradeUrl.flatMap(URL.init(string:)),
                message: gate.message
            )
        }

        guard (200..<300).contains(status) else {
            let problem = try? JSONDecoder.bd.decode(ErrorBody.self, from: data)
            throw BdError.http(status: status, path: path, message: problem?.message, code: problem?.error)
        }

        do {
            return try JSONDecoder.bd.decode(Response.self, from: data)
        } catch {
            throw BdError.decoding(underlying: error)
        }
    }
}

private struct ErrorBody: Decodable {
    let error: String?
    let message: String?

    // Each field on its own: a body whose `error` isn't a string still
    // gives its message.
    init(from decoder: any Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        error = try? container.decode(String.self, forKey: .error)
        message = try? container.decode(String.self, forKey: .message)
    }

    private enum CodingKeys: String, CodingKey { case error, message }
}

// MARK: - Transport seam

/// The one seam the kit exposes for tests: swap the network for a stub without
/// spinning up a server or reaching for URLProtocol.
public protocol BdTransport: Sendable {
    func send(_ request: URLRequest) async throws -> (Data, Int)
}

struct URLSessionTransport: BdTransport {
    func send(_ request: URLRequest) async throws -> (Data, Int) {
        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        return (data, status)
    }
}

// MARK: - Coding

extension JSONDecoder {
    /// Shared decoder. Keys arrive camelCase already, so no conversion — and
    /// dates arrive as ISO-8601 strings.
    static let bd: JSONDecoder = {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return decoder
    }()
}

extension JSONEncoder {
    static let bd: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }()
}
