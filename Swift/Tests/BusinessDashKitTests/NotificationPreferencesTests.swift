import Foundation
import Testing

@testable import BusinessDashKit

private func client(_ json: String, recorder: StubTransport.Recorder? = nil) -> BdClient {
    BdClient(
        host: URL(string: "https://www.businessdash.us")!,
        publishableKey: "pk_test",
        siteID: "site-123",
        transport: StubTransport(json: json, recorder: recorder)
    )
}

private func body(_ recorder: StubTransport.Recorder) throws -> [String: Any] {
    let data = try #require(recorder.request?.httpBody)
    return try #require(try JSONSerialization.jsonObject(with: data) as? [String: Any])
}

@Suite("Notification preferences")
struct NotificationPreferencesTests {
    @Test("Shipping settings: GET notifications/preferences with the session, decoded")
    func shippingRead() async throws {
        let recorder = StubTransport.Recorder()
        let prefs = try await client(
            #"""
            {"exists":true,"inAppEvents":{"order.shipped":true},"emailEvents":{},
             "smsEvents":{"order.delivered":true},"webhookEvents":{},
             "emailAddress":null,"phoneNumber":"+15558675309","webhookUrl":null,
             "webhookHasSigningSecret":false,"emailVerified":false,"phoneVerified":true}
            """#,
            recorder: recorder
        ).portal(sessionToken: "tok").shippingNotificationPreferences()

        #expect(prefs.smsEvents["order.delivered"] == true)
        #expect(prefs.phoneVerified)
        #expect(prefs.phoneNumber == "+15558675309")
        #expect(recorder.request?.httpMethod == "GET")
        #expect(recorder.request?.url?.path.hasSuffix("/notifications/preferences") == true)
        #expect(recorder.request?.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
    }

    @Test("Shipping update is a sparse PATCH; .clear sends null, nil sends nothing")
    func shippingUpdate() async throws {
        let recorder = StubTransport.Recorder()
        let saved = try await client(#"{"ok":true}"#, recorder: recorder)
            .portal(sessionToken: "tok")
            .updateShippingNotificationPreferences(
                .init(smsEvents: ["order.shipped": true], phoneNumber: .set("+15558675309"), webhookUrl: .clear)
            )

        #expect(saved.ok)
        #expect(recorder.request?.httpMethod == "PATCH")
        let sent = try body(recorder)
        #expect((sent["smsEvents"] as? [String: Bool]) == ["order.shipped": true])
        #expect(sent["phoneNumber"] as? String == "+15558675309")
        #expect(sent["webhookUrl"] is NSNull)
        #expect(sent["emailAddress"] == nil)
        #expect(sent["emailEvents"] == nil)
    }

    @Test("Portal matrix: in_app decodes as inApp; updates POST { preferences }")
    func portalMatrix() async throws {
        let json = #"""
        {"preferences":{"marketing":{"email":true,"sms":false,"push":false,"in_app":true}},
         "categories":[{"id":"marketing","label":"Marketing","description":"News",
           "defaults":{"email":true,"sms":false,"push":false,"in_app":true}},
          {"id":"billing","label":"Billing","description":"Receipts",
           "defaults":{"email":true,"sms":false,"push":false,"in_app":true},"required":{"email":true}}],
         "channels":["email","sms","push","in_app"]}
        """#
        let read = try await client(json).portal(sessionToken: "tok").notificationPreferences()
        #expect(read.preferences["marketing"]?.inApp == true)
        #expect(read.categories.last?.required?["email"] == true)

        let recorder = StubTransport.Recorder()
        _ = try await client(json, recorder: recorder)
            .portal(sessionToken: "tok", organizationID: "org-9")
            .updateNotificationPreferences(["marketing": ["sms": true]])
        #expect(recorder.request?.httpMethod == "POST")
        #expect(recorder.request?.url?.path.hasSuffix("/customer-portal/notification-preferences") == true)
        #expect(recorder.request?.value(forHTTPHeaderField: "X-BD-Customer-Portal-Org") == "org-9")
        let sent = try body(recorder)
        #expect((sent["preferences"] as? [String: [String: Bool]]) == ["marketing": ["sms": true]])
    }

    @Test("Verification reads the server's real response and sends X-BD-Session-Token")
    func verification() async throws {
        let recorder = StubTransport.Recorder()
        let started = try await client(
            #"{"ok":true,"message":"We texted a code to +1 555…","flow":"otp"}"#,
            recorder: recorder
        ).portal(sessionToken: "tok").startPhoneVerification("+15558675309")
        #expect(started.flow == "otp")
        #expect(recorder.request?.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
        #expect(try body(recorder)["kind"] as? String == "phone")

        let confirmed = try await client(
            #"{"ok":true,"verifiedKind":"phone","destination":"+15558675309"}"#
        ).portal(sessionToken: "tok").confirmVerification(token: "123456")
        #expect(confirmed.verifiedKind == "phone")
        #expect(confirmed.destination == "+15558675309")
    }

    /// The older entry point. It sent `X-Bd-Customer-Session`, which the
    /// server never read, so every call came back "sign in first".
    @Test("client.verification(sessionToken:) sends the header the server reads")
    func legacyVerificationHeader() async throws {
        let recorder = StubTransport.Recorder()
        let started = try await client(
            #"{"ok":true,"message":"Check your inbox","flow":"link"}"#,
            recorder: recorder
        ).verification(sessionToken: "tok").startEmail("a@b.co")
        #expect(started.ok)
        #expect(recorder.request?.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
        #expect(recorder.request?.value(forHTTPHeaderField: "X-Bd-Customer-Session") == nil)
    }
}
