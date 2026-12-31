import Foundation
import Synchronization
import Testing

@testable import BdStarterApp
@testable import BusinessDashKit

private let mine = UUID(uuidString: "4A7C2E90-0000-8000-8000-000000000001")!
private let plans = #"{"items":[{"id":"p1","name":"Gold","description":null,"imageUrl":null,"amountCents":2500,"interval":"month","planGroup":null,"trialDays":14,"isFeatured":true,"features":null,"prices":[{"id":"m","label":"Monthly","kind":"recurring","interval":"month","intervalCount":1,"amountCents":2500,"currency":"USD","isDefault":true,"bonuses":[],"promotion":null},{"id":"y","label":"Annual","kind":"recurring","interval":"year","intervalCount":1,"amountCents":25000,"currency":"USD","isDefault":false,"bonuses":[],"promotion":null}]},{"id":"p2","name":"Web only","description":null,"imageUrl":null,"amountCents":900,"interval":"month","planGroup":null,"trialDays":null,"isFeatured":false,"features":null,"prices":[{"id":"w","label":"Monthly","kind":"recurring","interval":"month","intervalCount":1,"amountCents":900,"currency":"USD","isDefault":true,"bonuses":[],"promotion":null}]}]}"#

/// BusinessDash: answers by the end of the path, and can be changed as it goes.
private final class FakeBd: BdTransport {
    let answers: Mutex<[String: (Int, String)]>
    let sent = Mutex<[String]>([])
    /// The App Store countries the app said it's in.
    let countries = Mutex<[String]>([])

    init(selling: Bool = true, held: [String] = [], records: (Int, String) = (200, #"{"planId":"p1","hasAccess":true,"expiresAt":null}"#)) {
        let heldList = held.map { "\"\($0)\"" }.joined(separator: ",")
        answers = Mutex([
            "app-store/products": (200, selling
                ? #"{"acceptsPurchases":true,"reason":null,"products":[{"productId":"gold.monthly","planId":"p1","priceId":"m"},{"productId":"gone","planId":"p1","priceId":"y"}]}"#
                : #"{"acceptsPurchases":false,"reason":"plan_required","products":[]}"#),
            "customer-portal/app-store": (200, #"{"acceptsPurchases":\#(selling),"reason":null,"accountToken":"\#(mine.uuidString.lowercased())","heldElsewherePlanIds":[\#(heldList)]}"#),
            "app-store/purchases": records,
            "v1/subscriptions": (200, plans)
        ])
    }

    func answer(_ path: String, _ status: Int, _ json: String) { answers.withLock { $0[path] = (status, json) } }

    func send(_ request: URLRequest) async throws -> (Data, Int) {
        let path = request.url?.path() ?? ""
        if let country = request.url?.query()?.split(separator: "storefront=").last, path.hasSuffix("app-store") || path.hasSuffix("app-store/products") {
            countries.withLock { $0.append(String(country)) }
        }
        if path.hasSuffix("app-store/purchases") {
            let body = (try? JSONDecoder().decode([String: String].self, from: request.httpBody ?? Data())) ?? [:]
            sent.withLock { $0.append(body["signedTransaction"] ?? "?") }
        }
        let found = answers.withLock { all in all.first { path.hasSuffix($0.key) }?.value }
        return (Data((found?.1 ?? "{}").utf8), found?.0 ?? 404)
    }

    /// A business on the free plan, asked for a customer in the US.
    static func sendingToTheBrowser() -> FakeBd {
        let bd = FakeBd()
        bd.answer("app-store/products", 200, #"{"acceptsPurchases":false,"reason":"use_web_checkout","products":[]}"#)
        bd.answer("customer-portal/app-store", 200, #"{"acceptsPurchases":false,"reason":"use_web_checkout","accountToken":"\#(mine.uuidString)","heldElsewherePlanIds":[]}"#)
        return bd
    }

    var client: BdClient {
        BdClient(host: URL(string: "https://bd.test")!, publishableKey: "pk_test", siteID: "s1", transport: self)
    }
    var portal: PortalResource { client.portal(sessionToken: "tok") }
}

/// Apple: counts the payment sheets it showed, and what was finished.
@MainActor
private final class FakeStore: PlanStore {
    var sheets: [UUID] = []
    var waiting: [PlanPurchase] = []
    var owned: [PlanPurchase] = []
    let finished = Counter()

    final class Counter: Sendable {
        let value = Mutex(0)
        var count: Int { value.withLock(\.self) }
    }

    func purchase(_ signed: String, for token: UUID? = mine) -> PlanPurchase {
        let finished = finished
        return PlanPurchase(productID: "gold.monthly", accountToken: token, signed: signed) {
            finished.value.withLock { $0 += 1 }
        }
    }

    func offers(for productIDs: [String]) async throws -> [String: PlanOffer] {
        ["gold.monthly": PlanOffer(productID: "gold.monthly", text: "29,99 €/month")]
    }
    func buy(_ productID: String, accountToken: UUID, show: ShowPurchaseSheet) async throws -> PlanStoreResult {
        sheets.append(accountToken)
        return .bought(purchase("receipt"))
    }
    func unfinished() async -> [PlanPurchase] { waiting }
    func current() async -> [PlanPurchase] { owned }
    func sync() async throws {}
    func updates() -> AsyncStream<PlanPurchase> { AsyncStream { $0.finish() } }
}

@MainActor
@Suite("Plans sold through a store")
struct PlanPurchasesTests {
    private let store = FakeStore()
    private let noSheet: ShowPurchaseSheet = { _, _ in .userCancelled }

    private func purchases(_ bd: FakeBd, in country: String? = "DEU") -> PlanPurchases {
        let all = PlanPurchases(store: store, storeCountry: { country })
        all.follow(bd.portal)
        return all
    }

    @Test("Shows only what the store sells, at the store's price")
    func onSale() async throws {
        let bd = FakeBd()
        let model = PlansViewModel()
        await model.load(client: bd.client, portal: nil, purchases: purchases(bd))
        guard case .loaded(let list) = model.state else { Issue.record("not loaded"); return }
        #expect(model.checkout == .apple)
        #expect(bd.countries.withLock(\.self) == ["DEU"])
        #expect(list.plans.map(\.name) == ["Gold"])
        #expect(list.plans[0].waysToPay.map(\.text) == ["29,99 €/month"])
        // The website's free trial isn't one Apple gives.
        #expect(list.plans[0].trialDays == nil)
    }

    @Test("Offers nothing once the business may not sell")
    func closedShop() async throws {
        let bd = FakeBd(selling: false)
        let list = try await purchases(bd).plansOnSale(PlanList(plans: PlanList.samples.plans, isSample: false), client: bd.client).list
        #expect(list.plans.isEmpty)
        #expect(!list.isSample)
    }

    @Test("Sells in the browser, at the website's prices, where BusinessDash says so")
    func browser() async {
        let bd = FakeBd.sendingToTheBrowser()
        let model = PlansViewModel()
        await model.load(client: bd.client, portal: nil, purchases: purchases(bd, in: "USA"))
        guard case .loaded(let list) = model.state else { Issue.record("not loaded"); return }
        #expect(model.checkout == .browser)
        #expect(bd.countries.withLock(\.self) == ["USA"])
        #expect(list.plans.map(\.name) == ["Gold", "Web only"])
        #expect(list.plans[0].waysToPay.allSatisfy { $0.offer == nil })
    }

    @Test("Without an App Store country it sends nobody to the browser")
    func noCountry() async {
        let bd = FakeBd.sendingToTheBrowser()
        let model = PlansViewModel()
        await model.load(client: bd.client, portal: nil, purchases: purchases(bd, in: nil))
        #expect(model.checkout == .off)
    }

    @Test("Moving to the US before paying opens no sheet, and charges nothing")
    func moved() async {
        let bd = FakeBd()
        let all = PlanPurchases(store: store, storeCountry: { "USA" })
        all.follow(bd.portal)
        bd.answer("customer-portal/app-store", 200, #"{"acceptsPurchases":false,"reason":"use_web_checkout","accountToken":"\#(mine.uuidString)","heldElsewherePlanIds":[]}"#)
        #expect(await all.buy("gold.monthly", planID: "p1", show: noSheet) == .useWebCheckout)
        #expect(store.sheets.isEmpty)
        #expect(bd.countries.withLock(\.self) == ["USA"])
    }

    @Test("Buys for the signed-in customer, and finishes once BusinessDash has it")
    func buys() async {
        let bd = FakeBd()
        let all = purchases(bd)
        var told = 0
        all.onRecorded = { told += 1 }
        #expect(await all.buy("gold.monthly", planID: "p1", show: noSheet) == .bought)
        #expect(store.sheets == [mine])
        #expect(bd.sent.withLock(\.self) == ["receipt"])
        #expect(store.finished.count == 1)
        #expect(told == 1)
    }

    @Test("Never opens Apple's sheet when BusinessDash says no, or can't be asked")
    func asksFirst() async {
        #expect(await purchases(FakeBd(selling: false)).buy("gold.monthly", planID: "p1", show: noSheet) == .closed)
        #expect(await purchases(FakeBd(held: ["p1"])).buy("gold.monthly", planID: "p1", show: noSheet) == .heldElsewhere)
        let down = FakeBd()
        down.answer("customer-portal/app-store", 500, "{}")
        #expect(await purchases(down).buy("gold.monthly", planID: "p1", show: noSheet) == .unavailable)
        down.answer("customer-portal/app-store", 401, "{}")
        #expect(await purchases(down).buy("gold.monthly", planID: "p1", show: noSheet) == .signIn)
        #expect(await PlanPurchases(store: store).buy("gold.monthly", planID: "p1", show: noSheet) == .signIn)
        store.owned = [store.purchase("theirs", for: UUID())]
        #expect(await purchases(FakeBd()).buy("gold.monthly", planID: "p1", show: noSheet) == .otherAccount)
        #expect(store.sheets.isEmpty)
    }

    @Test("A payment BusinessDash hasn't taken is kept, and sent again")
    func keepsTrying() async {
        let bd = FakeBd(records: (503, "{}"))
        let all = purchases(bd)
        #expect(await all.buy("gold.monthly", planID: "p1", show: noSheet) == .unconfirmed)
        #expect(store.finished.count == 0)

        store.waiting = [store.purchase("receipt")]
        bd.answer("app-store/purchases", 200, #"{"planId":"p1","hasAccess":true,"expiresAt":null}"#)
        await all.settle()
        #expect(store.finished.count == 1)
        #expect(all.recorded == 1)
    }

    @Test("Restoring says whether it opened anything")
    func restores() async throws {
        store.owned = [store.purchase("old")]
        #expect(try await purchases(FakeBd()).restore())
        #expect(try await !purchases(FakeBd(records: (409, "{}"))).restore())
        #expect(try await !purchases(FakeBd(records: (200, #"{"planId":"p1","hasAccess":false,"expiresAt":null}"#))).restore())
    }

    @Test("A screen that said no asks again after a purchase")
    func paywallAsksAgain() async {
        let paywall = PaywallStore()
        #expect(await paywall.check("pro") { .upgrade } == .upgrade)
        let before = paywall.asksAgain
        paywall.recheck()
        #expect(paywall.asksAgain == before + 1)
        #expect(await paywall.check("pro") { .allowed } == .allowed)
    }

    @Test("Only `apple` sells through Apple, and Apple's plans are cancelled with Apple")
    func policy() {
        #expect(PlanCheckoutPolicy.decide(setting: " Apple ", isFromAppStore: true, storeCountry: "USA") == .apple)
        // Apple's checkout isn't there in a Mac app handed out directly.
        #expect(PlanCheckoutPolicy.decide(setting: "apple", isFromAppStore: false, storeCountry: "FRA") == .browser)
        #expect(PlanCheckoutPolicy.decide(setting: "", isFromAppStore: true, storeCountry: "FRA") == .off)
        let held = PlanSummary(.object(["subscription": .object([
            "hasAccess": .bool(true), "provider": .string("app_store"), "type": .string("monthly_subscribed")
        ])]))
        #expect(held?.canChange == false)
        #expect(held?.note.contains("Apple account") == true)
    }
}
