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

private func view(_ json: String) throws -> ProductView {
    ProductView(try JSONDecoder.bd.decode(JSONValue.self, from: Data(json.utf8)))
}

@Suite("Post HTML")
struct PostHtmlTests {
    struct Fixture: Decodable {
        struct Case: Decodable, CustomTestStringConvertible {
            let input: String
            let output: String
            var testDescription: String { input.debugDescription }
        }
        let cases: [Case]
    }

    /// The TypeScript's answers (the same file the server starters replay).
    static let cases: [Fixture.Case] = {
        let url = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .appendingPathComponent("Fixtures/post-html-parity.json")
        guard let data = try? Data(contentsOf: url),
              let fixture = try? JSONDecoder().decode(Fixture.self, from: data) else { return [] }
        return fixture.cases
    }()

    @Test func fixtureLoads() {
        #expect(Self.cases.count >= 20)
    }

    @Test("safe() gives what safePostHtml gives", arguments: cases)
    func matchesTypeScript(_ testCase: Fixture.Case) {
        #expect(PostHtml.safe(testCase.input) == testCase.output)
    }

    @Test("A form in a post is a block of its own; in a quote it stays a link")
    func forms() {
        let blocks = PostBlocks.from("<p>Before</p><div class=\"bd-form-embed bd-form-id--1 bd-form--bake%20sale\"><a href=\"https://acme.example/f/bake%20sale\">Bake &amp; sale</a></div><blockquote><div class=\"bd-form-embed bd-form--x\"><a href=\"https://acme.example/f/x\">X</a></div></blockquote><div class=\"bd-form-embed bd-form-id--2\">Not ready</div>")
        #expect(blocks.count == 4)
        #expect(blocks[1] == .form(slug: "bake sale", name: "Bake & sale", url: URL(string: "https://acme.example/f/bake%20sale")))
        guard case .quote = blocks[2], case .paragraph(let text) = blocks[3] else { Issue.record("wrong blocks"); return }
        #expect(String(text.characters) == "Not ready")
    }

    @Test("A post reads as blocks, with scripts and unsafe links gone")
    func blocks() {
        let blocks = PostBlocks.from("""
        <h2>Weeks 1 to 3</h2><p>Run <strong>easy</strong> &amp; <a href="https://example.com/x">read this</a>
        <a href="javascript:alert(1)">bad</a> <a href="/store">ours</a></p>
        <script>alert(1)</script>
        <ul><li>Monday<ul><li>20 min</li></ul>then rest</li><li>Friday</li></ul>
        <ol start="3"><li>Third</li></ol>
        <img src="https://img.example/a.jpg" alt="Shoe"><img src="/local.jpg">
        <blockquote>Easy means talking.</blockquote><pre>let x = 1</pre><hr>
        """)

        guard case .heading(2, let title) = blocks[0] else { Issue.record("no heading"); return }
        #expect(String(title.characters) == "Weeks 1 to 3")

        guard case .paragraph(let body) = blocks[1] else { Issue.record("no paragraph"); return }
        #expect(String(body.characters) == "Run easy & read this bad ours")
        let links = body.runs.compactMap(\.link)
        #expect(links == [URL(string: "https://example.com/x")!])
        #expect(body.runs.contains { $0.inlinePresentationIntent == .stronglyEmphasized })

        guard case .list(let items) = blocks[2] else { Issue.record("no list"); return }
        #expect(items.map(\.marker) == ["•", "◦", "", "•"])
        #expect(items.map { String($0.text.characters) } == ["Monday", "20 min", "then rest", "Friday"])
        #expect(items.map(\.depth) == [0, 1, 0, 0])

        guard case .list(let numbered) = blocks[3] else { Issue.record("no numbered list"); return }
        #expect(numbered.first?.marker == "3.")

        #expect(blocks[4] == .image(url: URL(string: "https://img.example/a.jpg")!, alt: "Shoe"))
        guard case .quote = blocks[5] else { Issue.record("no quote"); return }
        #expect(blocks[6] == .code("let x = 1"))
        #expect(blocks[7] == .rule)
        #expect(blocks.count == 8)
    }

    @Test func readingTimeAndDate() {
        #expect(PostHtml.readingMinutes("<p>" + String(repeating: "word ", count: 700) + "</p>") == 3)
        #expect(PostHtml.date("2026-11-18T15:00:00.000Z") == "November 18, 2026")
    }
}

@Suite("Product page")
struct ProductViewTests {
    static let shoe = """
    {"id":"p1","name":"Trainer","category":{"name":"Shoes"},
     "productImages":[{"url":"b.jpg","order":2},{"url":"a.jpg","order":1}],
     "variants":[{"id":"v1","name":"Blue","price":120,"stock":0},{"id":"v2","name":"Black","price":120}],
     "variantImages":[{"variantId":"v2","url":"black.jpg","order":1}],
     "crossVariantTitles":[{"id":"t1","title":"Size","variantId":null}],
     "crossVariants":[
       {"id":"o3","crossVariantTitleId":"t1","value":"L","price":5,"stock":3},
       {"id":"o1","crossVariantTitleId":"t1","value":"S","price":9,"pricingBehavior":"note"},
       {"id":"o2","crossVariantTitleId":"t1","value":"M","price":0,"isLive":false}],
     "specifications":{"features":["Light"],"groups":[{"name":"Fit","rows":[{"label":"Drop","value":"8 mm"},{"label":"","value":"x"}]}]}}
    """

    @Test("Opens on the first variant that can be bought, with its own photos")
    func defaultsAndGallery() throws {
        let product = try view(Self.shoe)
        #expect(product.defaultVariant?.id == "v2")
        #expect(product.gallery(for: "v2") == ["black.jpg"])
        #expect(product.gallery(for: "v1") == ["a.jpg", "b.jpg"])
        #expect(product.categoryName == "Shoes")
        #expect(product.specs == [SpecGroup(name: "Fit", rows: [.init(label: "Drop", value: "8 mm")])])
    }

    @Test("Sizes go smallest first; the price is 'from' until every group is chosen")
    func optionsAndPrice() throws {
        let product = try view(Self.shoe)
        #expect(product.optionGroups(for: "v2").first?.values.map(\.value) == ["S", "M", "L"])

        let open = product.price(variantID: "v2", chosen: [:])
        #expect(open == ProductPrice(amount: 120, from: true, stock: nil, ready: false))

        let large = product.price(variantID: "v2", chosen: ["t1": "o3"])
        #expect(large == ProductPrice(amount: 125, from: false, stock: 3, ready: true))
        #expect(product.chosenOptions(variantID: "v2", chosen: ["t1": "o3"]) == ["Size": "L"])

        #expect(product.price(variantID: "v2", chosen: ["t1": "o2"]).ready == false)
        #expect(product.price(variantID: "v1", chosen: [:]).amount == nil)
    }
}

private func json(_ text: String) throws -> JSONValue {
    try JSONDecoder.bd.decode(JSONValue.self, from: Data(text.utf8))
}

@Suite("Price releases")
struct PriceReleaseTests {
    static let release = """
    {"name":"Founder's Edition","currency":"usd","label":"First 500 founders","priceCents":2999,"remaining":500,"tiers":[{"label":"First 500 founders","priceCents":2999,"quantity":500,"remaining":500,"state":"open"},{"label":"Next 1,000 founders","priceCents":3499,"quantity":1000,"remaining":1000,"state":"upcoming"},{"label":"Final founder release","priceCents":3999,"quantity":null,"remaining":null,"state":"upcoming"}]}
    """

    /// The shoe of "Product page", with `priceRelease` set to `release`.
    static func shoe(priceRelease release: String) -> String {
        String(ProductViewTests.shoe.dropLast(1)) + #","priceRelease":"# + release + "}"
    }

    @Test("A running release reads with its whole ladder")
    func parses() throws {
        let release = try #require(try view(Self.shoe(priceRelease: Self.release)).priceRelease)
        #expect(release.name == "Founder's Edition")
        #expect(release.currency == "usd")
        #expect(release.label == "First 500 founders")
        #expect(release.priceCents == 2999)
        #expect(release.price == 29.99)
        #expect(release.remaining == 500)
        #expect(release.tiers == [
            .init(label: "First 500 founders", priceCents: 2999, quantity: 500, remaining: 500, state: .open),
            .init(label: "Next 1,000 founders", priceCents: 3499, quantity: 1000, remaining: 1000, state: .upcoming),
            .init(label: "Final founder release", priceCents: 3999, quantity: nil, remaining: nil, state: .upcoming),
        ])
    }

    @Test("Absent, null and malformed all read as no release")
    func missing() throws {
        #expect(try view(ProductViewTests.shoe).priceRelease == nil)
        #expect(try view(Self.shoe(priceRelease: "null")).priceRelease == nil)
        #expect(try view(Self.shoe(priceRelease: #""soon""#)).priceRelease == nil)
        #expect(try view(Self.shoe(priceRelease: "[]")).priceRelease == nil)
        #expect(try view(Self.shoe(priceRelease: #"{"name":"x","label":"y"}"#)).priceRelease == nil)
        #expect(try view(Self.shoe(priceRelease: #"{"priceCents":"2999"}"#)).priceRelease == nil)
    }

    @Test("A state added later and a step without a price don't break the ladder")
    func lenient() throws {
        let release = try #require(try view(Self.shoe(priceRelease: """
        {"priceCents":2999,"tiers":[{"label":"A","priceCents":2999,"state":"paused"},{"label":"B"},"x"]}
        """)).priceRelease)
        #expect(release.currency == "usd")
        #expect(release.remaining == nil)
        #expect(release.tiers == [.init(label: "A", priceCents: 2999, quantity: nil, remaining: nil, state: .unknown("paused"))])
    }

    @Test("While a release runs the price is the release's, whatever is chosen")
    func price() throws {
        let product = try view(Self.shoe(priceRelease: Self.release))

        // Options still open: no "from", checkout charges the one price.
        #expect(product.price(variantID: "v2", chosen: [:]) == ProductPrice(amount: 29.99, from: false, stock: nil, ready: false))
        // The $125 option adds nothing; its stock still counts.
        #expect(product.price(variantID: "v2", chosen: ["t1": "o3"]) == ProductPrice(amount: 29.99, from: false, stock: 3, ready: true))
        // What can't be bought still can't.
        #expect(product.price(variantID: "v2", chosen: ["t1": "o2"]) == ProductPrice(amount: nil, from: false, stock: 0, ready: false))
        #expect(product.price(variantID: "v1", chosen: [:]).amount == nil)

        // A product with no options: the release's price, not the variant's.
        let plain = try view(#"{"id":"p2","name":"Founders","variants":[{"id":"v","name":"Default","price":39.99}],"priceRelease":"# + Self.release + "}")
        #expect(plain.price(variantID: "v", chosen: [:]) == ProductPrice(amount: 29.99, from: false, stock: nil, ready: true))
    }
}

@Suite("Already unlocked")
struct UnlocksTests {
    /// Plus and Arcade each open one unlock; Founders is the bundle, listed
    /// under both. The shirt is in the shop and under no unlock.
    static let catalog = """
    {"unlocks":[
      {"name":"plus","trialDays":0,"products":[
        {"id":"plus-product","variantId":"v1","name":"Plus","priceCents":1999,"currency":"usd"},
        {"id":"founders","variantId":"v3","name":"Founders Edition","priceCents":2999,"currency":"usd"}],"plans":[]},
      {"name":"games","trialDays":7,"products":[
        {"id":"arcade","variantId":"v2","name":"Arcade","priceCents":999,"currency":"usd"},
        {"id":"founders","variantId":"v3","name":"Founders Edition","priceCents":2999,"currency":"usd"}],"plans":[]}],
     "storage":{}}
    """

    private func already(_ productID: String, _ customerUnlocks: String) throws -> Bool {
        try Unlocks.alreadyUnlocked(productID: productID, catalog: json(Self.catalog), customerUnlocks: json(customerUnlocks))
    }

    @Test("A product the customer bought is already unlocked")
    func boughtItself() throws {
        let mine = #"{"unlocks":["plus"],"unlocked":["plus"]}"#
        #expect(try already("plus-product", mine))
        #expect(try !already("arcade", mine))
        #expect(try Unlocks.unlockedForGood(json(mine)) == ["plus"])
    }

    @Test("What a bought bundle includes is already unlocked, and so is the bundle")
    func includedInBundle() throws {
        let mine = #"{"unlocks":["games","plus"],"unlocked":["games","plus"]}"#
        #expect(try already("plus-product", mine))
        #expect(try already("arcade", mine))
        #expect(try already("founders", mine))
        #expect(try Unlocks.unlockedForGood(json(mine)) == ["games", "plus"])
    }

    @Test("A bundle can still be bought while one of its unlocks is missing")
    func bundleStillBuyable() throws {
        #expect(try !already("founders", #"{"unlocked":["plus"]}"#))
    }

    @Test("A product no unlock lists is never already unlocked")
    func unlisted() throws {
        #expect(try !already("shirt", #"{"unlocked":["games","plus"]}"#))
    }

    @Test("Without `unlocked` nothing is already unlocked")
    func olderServer() throws {
        // A plan or a trial opens `plus` here, which is not for good.
        let mine = #"{"unlocks":["games","plus"]}"#
        #expect(try !already("plus-product", mine))
        #expect(try !already("founders", mine))
        #expect(try Unlocks.unlockedForGood(json(mine)).isEmpty)
        #expect(try !already("plus-product", "null"))
        #expect(try !already("plus-product", #"{"unlocked":"plus"}"#))
        #expect(try !Unlocks.alreadyUnlocked(productID: "plus-product", catalog: json("{}"), customerUnlocks: json(#"{"unlocked":["plus"]}"#)))
    }
}

@Suite("Shop and blog wire shapes")
struct ShopWireTests {
    @Test("The grid's category counts carry categoryId, and the price range is in dollars")
    func gridMeta() async throws {
        let grid = try await client(#"""
        {"items":[{"id":"p1","name":"Sock","cheapestPriceCents":1800,"isNew":true,"hasMultipleVariants":false}],
         "categoryCounts":[{"categoryId":"c1","count":4}],"priceRange":{"minDollars":18,"maxDollars":125},"nextCursor":null}
        """#).storefront.grid()
        #expect(grid.categoryCounts?.first?.categoryId == "c1")
        #expect(grid.priceRange?.maxDollars == 125)
        #expect(grid.items.first?.isNew == true)
    }

    @Test("Filters go out in cents")
    func gridFilters() async throws {
        let recorder = StubTransport.Recorder()
        _ = try await client(#"{"items":[]}"#, recorder: recorder).storefront
            .grid(minPriceCents: 2000, minRating: 4, sort: "price-asc")
        let url = try #require(recorder.request?.url?.absoluteString)
        #expect(url.contains("minPriceCents=2000"))
        #expect(url.contains("minRating=4"))
        #expect(!url.contains("maxPriceCents"))
    }

    @Test("An add-on goes in as its first variant, whose id is variantId")
    func addonVariant() throws {
        let json = #"{"id":"a1","addonProductId":"p2","addonName":"Socks","variants":[{"variantId":"v9","priceCents":1800}]}"#
        let addon = try JSONDecoder.bd.decode(StoreAddon.self, from: Data(json.utf8))
        #expect(addon.firstVariantID == "v9")
    }

    @Test("A cart line is productName · variantTitle")
    func cartLine() async throws {
        let cart = try await client(#"""
        {"items":[{"id":"i1","productName":"Trainer","variantTitle":"Size 42","quantity":2,"unitPrice":120}],
         "subtotal":240,"currency":"usd","itemCount":2}
        """#).cart(visitorToken: "v").snapshot()
        #expect(cart.items.first?.title == "Trainer · Size 42")
        #expect(cart.units == 2)
    }

    @Test("Likes and comments send the session as X-BD-Session-Token")
    func sessionHeader() async throws {
        let recorder = StubTransport.Recorder()
        let likes = try await client(#"{"liked":true,"likesCount":3}"#, recorder: recorder).blog
            .toggleLike(slug: "a b", sessionToken: "tok")
        #expect(likes.liked)
        #expect(recorder.request?.value(forHTTPHeaderField: "X-BD-Session-Token") == "tok")
        #expect(recorder.request?.url?.path.hasSuffix("blog/posts/a%20b/like") == true)
    }
}
