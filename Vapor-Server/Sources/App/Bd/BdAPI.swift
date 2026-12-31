import Foundation
import Vapor

/// Every call the JS SDK makes, as `JSONValue`.
///
/// ```swift
/// let api = bd.api(sessionToken: token)
/// let invoices = try await api.customerPortal.listInvoices(query: ["unpaid": "true"])
/// let job = try await api.customerPortal.getJob(jobId: id)
/// ```
///
/// The methods are generated from the JS SDK (`Endpoints.generated.swift`) and
/// keep its names: `api.customerPortal.listInvoices` here is
/// `client.customerPortal.listInvoices` there, so its docs apply. This server
/// holds a secret key, so every call is included, staff ones too.
///
/// Prefer a typed resource (`PortalResource`, `bd.storefront`, …) where one
/// exists. This is the layer that guarantees nothing is missing.
///
/// Pass the tokens the calls need and each call sends the right header:
/// `sessionToken` for anything about a signed-in customer, `cartVisitor` for
/// an anonymous shopper's cart, `portalOrganizationID` to pick one company's
/// portal, `visitorKey` for the consent banner, `donorToken` (the
/// `bd_donor_token` in a donor's emailed link) for their monthly gifts.
struct BdAPI: Sendable {
    let client: BdClient
    var sessionToken: String?
    var cartVisitor: String?
    var portalOrganizationID: String?
    var visitorKey: String?
    var donorToken: String?

    /// The customer headers a call sends, as the JS SDK names them.
    enum Header: Sendable {
        case session, cartVisitor, portalOrg, visitorKey, authSession, donorToken
    }

    /// The site id, escaped for a path. Not `site`: that is a JS SDK group.
    var siteSegment: String { client.siteID.pathEscaped }

    static func segment(_ value: String) -> String { value.pathEscaped }

    func send(
        _ method: HTTPMethod,
        _ path: String,
        query: [String: String?] = [:],
        body: JSONValue? = nil,
        headers kinds: [Header]
    ) async throws -> JSONValue {
        var headers: [(String, String)] = []
        for kind in kinds {
            switch kind {
            case .session: if let sessionToken { headers.append(("X-BD-Session-Token", sessionToken)) }
            case .cartVisitor: if let cartVisitor { headers.append(("X-BD-Cart-Visitor", cartVisitor)) }
            case .portalOrg:
                if let portalOrganizationID { headers.append(("X-BD-Customer-Portal-Org", portalOrganizationID)) }
            case .visitorKey: if let visitorKey { headers.append(("x-bd-visitor", visitorKey)) }
            case .authSession: if let sessionToken { headers.append(("x-bd-session", sessionToken)) }
            case .donorToken: if let donorToken { headers.append(("x-bd-donor-token", donorToken)) }
            }
        }
        return try await client.send(method, path, query: query, body: body, headers: headers)
    }
}

extension BdClient {
    /// Every call the JS SDK makes. See `BdAPI`.
    func api(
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
