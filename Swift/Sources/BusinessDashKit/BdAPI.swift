import Foundation

/// Every call the JS SDK makes, as `JSONValue`.
///
/// ```swift
/// let api = client.api(sessionToken: session.token)
/// let invoices = try await api.customerPortal.listInvoices(query: ["unpaid": "true"])
/// let job = try await api.customerPortal.getJob(jobId: id)
/// ```
///
/// The methods are generated from the JS SDK (`Endpoints.generated.swift`) and
/// keep its names: `api.customerPortal.listInvoices` here is
/// `client.customerPortal.listInvoices` there, so its docs apply. Only the
/// calls a publishable key may make are included, because that is the only
/// key an app can hold.
///
/// Prefer a typed resource (`client.portal(...)`, `client.storefront`, …)
/// where one exists. This is the layer that guarantees nothing is missing.
///
/// Pass the tokens the calls need and each call sends the right header:
/// `sessionToken` for anything about a signed-in customer, `cartVisitor` for
/// an anonymous shopper's cart, `portalOrganizationID` to pick one company's
/// portal, `visitorKey` for the consent banner, `donorToken` (the
/// `bd_donor_token` in a donor's emailed link) for their monthly gifts.
public struct BdAPI: Sendable {
    public let client: BdClient
    public var sessionToken: String?
    public var cartVisitor: String?
    public var portalOrganizationID: String?
    public var visitorKey: String?
    public var donorToken: String?

    public init(
        client: BdClient,
        sessionToken: String? = nil,
        cartVisitor: String? = nil,
        portalOrganizationID: String? = nil,
        visitorKey: String? = nil,
        donorToken: String? = nil
    ) {
        self.client = client
        self.sessionToken = sessionToken
        self.cartVisitor = cartVisitor
        self.portalOrganizationID = portalOrganizationID
        self.visitorKey = visitorKey
        self.donorToken = donorToken
    }

    /// The customer headers a call sends, as the JS SDK names them.
    enum Header: Sendable {
        case session, cartVisitor, portalOrg, visitorKey, authSession, donorToken
    }

    /// The site id, escaped for a path. Not `site`: that is a JS SDK group.
    var siteSegment: String { BdClient.escape(client.siteID) }

    func send(
        _ method: String,
        _ path: String,
        query: [String: String?] = [:],
        body: JSONValue? = nil,
        headers kinds: [Header]
    ) async throws -> JSONValue {
        var headers: [String: String] = [:]
        for kind in kinds {
            switch kind {
            case .session: headers["X-BD-Session-Token"] = sessionToken
            case .cartVisitor: headers["X-BD-Cart-Visitor"] = cartVisitor
            case .portalOrg: headers["X-BD-Customer-Portal-Org"] = portalOrganizationID
            case .visitorKey: headers["x-bd-visitor"] = visitorKey
            case .authSession: headers["x-bd-session"] = sessionToken
            case .donorToken: headers["x-bd-donor-token"] = donorToken
            }
        }
        let data = try body.map { try JSONEncoder.bd.encode($0) }
        return try await client.send(method: method, path: path, query: query, body: data, headers: headers)
    }
}

extension BdClient {
    /// Every call the JS SDK makes. See ``BdAPI``.
    public func api(
        sessionToken: String? = nil,
        cartVisitor: String? = nil,
        portalOrganizationID: String? = nil,
        visitorKey: String? = nil,
        donorToken: String? = nil
    ) -> BdAPI {
        BdAPI(
            client: self,
            sessionToken: sessionToken,
            cartVisitor: cartVisitor,
            portalOrganizationID: portalOrganizationID,
            visitorKey: visitorKey,
            donorToken: donorToken
        )
    }
}
