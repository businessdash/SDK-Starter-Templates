import Vapor

/// Beta sign-up: a beta, early access list or waitlist the business runs from
/// its dashboard (Support → Betas & waitlists).
///
/// ```swift
/// let answer = await bd.access.program("my-beta", session: token)
/// await bd.access.apply(to: "my-beta", session: token, role: "tester", note: "Hello")
/// ```
///
/// An answer's body has `program` and `standing`: null when nobody is signed
/// in, else its `status` is `none` until they apply, then `pending`,
/// `approved` or `declined`. `/api/bd-auth/access/{program}`
/// (`AccessController`) is the same for pages and apps that ask as JSON.
struct BdAccess: Sendable {
    static let unavailable = "This isn't available just now. Try again in a minute."

    let client: BdClient

    /// The program, and where the customer stands. An expired session reads as signed out.
    func program(_ key: String, session: String? = nil) async -> AccountController.CustomerAnswer {
        let answer = await send(.GET, key, session: session)
        if session != nil, case .refused(status: 401, _, _) = answer {
            return await send(.GET, key, session: nil)
        }
        return answer
    }

    /// Apply for the signed-in customer. Asking twice is harmless: it answers
    /// with the first request.
    func apply(
        to key: String, session: String, role: String? = nil, note: String? = nil,
        source: String? = nil, device: String? = nil, locale: String? = nil
    ) async -> AccountController.CustomerAnswer {
        let fields = ["role": role, "note": note, "source": source, "device": device, "locale": locale]
        return await send(.POST, key, session: session, body: .object(
            fields.compactMapValues { $0.flatMap { $0.isEmpty ? nil : .string($0) } }
        ))
    }

    private func send(
        _ method: HTTPMethod, _ key: String, session: String?, body: JSONValue? = nil
    ) async -> AccountController.CustomerAnswer {
        let segment = key.addingPercentEncoding(withAllowedCharacters: .alphanumerics.union(.init(charactersIn: "-_"))) ?? ""
        guard let result = try? await client.once(
            method, "auth/access/\(segment)", body: body, headers: session.map { [("x-bd-session", $0)] } ?? []
        ) else {
            return .refused(status: 502, code: "unavailable", message: Self.unavailable)
        }
        guard (200..<300).contains(result.status), result.body["program"] != nil else {
            return AccountController.refusal(result, unavailable: Self.unavailable)
        }
        return .answered(result.body)
    }
}

extension BdClient {
    var access: BdAccess { BdAccess(client: self) }
}
