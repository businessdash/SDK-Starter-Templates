import Foundation

/// Everything `BusinessDashKit` can fail with.
public enum BdError: Error, Sendable {
    /// A non-2xx response. `code` is the platform's `error` (e.g.
    /// `session_token_invalid`, `storage_limit_reached`), for telling apart
    /// failures that share a status.
    case http(status: Int, path: String, message: String?, code: String? = nil)

    /// The org's billing / entitlement gate refused to serve.
    ///
    /// The platform signals this two ways and the client normalises both: a
    /// 402 on writes, and a **200** whose body carries
    /// `{ available: false, reason, upgradeUrl, message }` on reads. Reads use
    /// a body-only signal so a cached CDN response can't hard-fail a page —
    /// which also means a client that only inspects `statusCode` renders a
    /// silently empty screen and never notices.
    case accessRejected(reason: AccessRejectionReason, upgradeURL: URL?, message: String)

    /// The response body didn't match the expected shape.
    case decoding(underlying: any Error)

    /// The request never completed.
    case transport(underlying: any Error)

    /// `BdClient` was handed something it can't use.
    case configuration(String)
}

public enum AccessRejectionReason: String, Sendable {
    case planRequired = "plan_required"
    case paymentRequired = "payment_required"
    case serviceSuspended = "service_suspended"
}

extension BdError {
    /// The HTTP status of a non-2xx response; nil for anything else.
    public var status: Int? {
        if case .http(let status, _, _, _) = self { return status }
        return nil
    }

    /// The platform's error code of a non-2xx response (`error` in its body).
    public var code: String? {
        if case .http(_, _, _, let code) = self { return code }
        return nil
    }

    /// True when the failure means the org's site is lapsed or suspended, as
    /// opposed to a transient blip. Screens that want to show a specific
    /// notice branch on this; everything else falls back to local content.
    public var isUnavailable: Bool {
        switch self {
        case .accessRejected(let reason, _, _):
            return reason == .paymentRequired || reason == .serviceSuspended
        default:
            return false
        }
    }
}

extension BdError: LocalizedError {
    public var errorDescription: String? {
        switch self {
        case .http(let status, let path, let message, _):
            return message ?? "BD request to \(path) failed with status \(status)."
        case .accessRejected(_, _, let message):
            return message
        case .decoding(let underlying):
            return "Could not decode the BD response: \(underlying.localizedDescription)"
        case .transport(let underlying):
            return underlying.localizedDescription
        case .configuration(let message):
            return message
        }
    }
}

/// The body shape the access gate returns. Internal — callers see `BdError`.
struct AccessGateBody: Decodable, Sendable {
    let available: Bool
    let reason: String
    let message: String
    let upgradeUrl: String?
}
