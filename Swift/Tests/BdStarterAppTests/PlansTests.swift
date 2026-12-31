import Foundation
import Testing

@testable import BdStarterApp
@testable import BusinessDashKit

private struct FakeBd: BdTransport {
    let status: Int
    let json: String
    func send(_ request: URLRequest) async throws -> (Data, Int) { (Data(json.utf8), status) }
    var client: BdClient {
        BdClient(host: URL(string: "https://bd.test")!, publishableKey: "pk_test", siteID: "s1", transport: self)
    }
}

private let published = #"{"items":[{"id":"p1","name":"Gold","description":null,"imageUrl":null,"amountCents":2500,"interval":"month","planGroup":null,"trialDays":null,"isFeatured":true,"features":[{"text":"Everything","comingSoon":false}],"prices":[{"id":"m","label":"Monthly","kind":"recurring","interval":"month","intervalCount":1,"amountCents":2500,"currency":"USD","isDefault":true,"bonuses":[],"promotion":null},{"id":"q","label":"Quarterly","kind":"recurring","interval":"month","intervalCount":3,"amountCents":7000,"currency":"USD","isDefault":false,"bonuses":[],"promotion":null}]}]}"#

@MainActor
@Suite("Plans screen")
struct PlansTests {
    @Test("Samples stand in only while nothing is published")
    func samples() async {
        let model = PlansViewModel()
        await model.load(client: FakeBd(status: 200, json: #"{"items":[]}"#).client, portal: nil)
        guard case .loaded(let empty) = model.state else { Issue.record("not loaded"); return }
        #expect(empty == .samples)
        await model.load(client: FakeBd(status: 200, json: published).client, portal: nil)
        guard case .loaded(let real) = model.state else { Issue.record("not loaded"); return }
        #expect(!real.isSample)
        #expect(real.plans.map(\.name) == ["Gold"])
        #expect(real.plans[0].hasOtherPrices)
    }

    @Test("An outage shows an error, never made-up prices")
    func outage() async {
        let model = PlansViewModel()
        await model.load(client: FakeBd(status: 500, json: "{}").client, portal: nil)
        guard case .failed = model.state else { Issue.record("showed plans during an outage"); return }
    }

    @Test("A sample plan never opens checkout")
    func sampleCheckout() async throws {
        let model = PlansViewModel()
        await model.load(client: nil, portal: nil)
        let plan = PlanList.samples.plans[0]
        let paid = FakeBd(status: 200, json: #"{"sessionId":"cs","stripeUrl":"https://checkout.stripe.com/x"}"#).client
        let url = await model.startCheckout(plan: plan, price: try #require(plan.price(for: .month)), client: paid, sessionToken: "tok")
        #expect(url == nil)
    }

    @Test("The switch picks a plan's price, and leaves a one-time plan alone")
    func prices() {
        let plans = PlanList.samples.plans
        #expect(PlanList.samples.hasMonthlyAndYearly)
        #expect(plans[1].price(for: .year)?.amountCents == 49000)
        #expect(plans[2].price(for: .year)?.id == "sample-lifetime-once")
        #expect(!plans[1].hasOtherPrices)
    }

    @Test("Web checkout: a Mac app handed out directly, or the US App Store")
    func policy() {
        #expect(PlanCheckoutPolicy.decide(setting: "", isFromAppStore: false, storeCountry: nil) == .browser)
        #expect(PlanCheckoutPolicy.decide(setting: nil, isFromAppStore: true, storeCountry: "USA") == .browser)
        #expect(PlanCheckoutPolicy.decide(setting: nil, isFromAppStore: true, storeCountry: "FRA") == .off)
        #expect(PlanCheckoutPolicy.decide(setting: nil, isFromAppStore: true, storeCountry: nil) == .off)
        #expect(PlanCheckoutPolicy.decide(setting: "off", isFromAppStore: false, storeCountry: "USA") == .off)
    }
}
