import Foundation
import Testing

@testable import BusinessDashKit

/// A post's pictures at the writer's width and side. `wrapped-image-parity.json`
/// holds the SDK's answers; the Kotlin, Flutter, React Native and Windows apps
/// replay the same file.
@Suite("Post pictures")
struct PostPicturesTests {
    struct Layout: Decodable, Equatable {
        let size: String
        let side: String
    }

    struct Fixture: Decodable {
        struct Classes: Decodable {
            let classes: String?
            let layout: Layout?
        }

        struct Fit: Decodable {
            struct Answer: Decodable {
                let width: Double
                let side: String
                let wraps: Bool
            }

            let size: String
            let side: String
            let column: Double
            let collapseBelow: Double
            let fit: Answer
        }

        struct Pair: Decodable {
            let first: String
            let second: String
            let shareRow: Bool
        }

        let collapseBelow: Double
        let classes: [Classes]
        let fits: [Fit]
        let pairs: [Pair]
    }

    static let fixture: Fixture? = {
        let url = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .appendingPathComponent("Fixtures/wrapped-image-parity.json")
        guard let data = try? Data(contentsOf: url) else { return nil }
        return try? JSONDecoder().decode(Fixture.self, from: data)
    }()

    private func layout(_ size: String, _ side: String) throws -> PostPictureLayout {
        PostPictureLayout(
            size: try #require(PostPictureLayout.Size(rawValue: size)),
            side: try #require(PostPictureLayout.Side(rawValue: side))
        )
    }

    @Test("reads a picture's width and side as the SDK does")
    func classes() throws {
        let fixture = try #require(Self.fixture)
        #expect(fixture.collapseBelow == PostPictureLayout.collapseBelow)
        #expect(fixture.classes.count >= 16)
        for each in fixture.classes {
            let got = PostPictureLayout.from(classes: each.classes)
            let want = try each.layout.map { try layout($0.size, $0.side) }
            #expect(got == want, "\(each.classes ?? "(none)")")
        }
    }

    @Test("puts a picture in a column as the SDK does")
    func fits() throws {
        let fixture = try #require(Self.fixture)
        #expect(fixture.fits.count >= 12)
        for each in fixture.fits {
            let got = try layout(each.size, each.side).fit(column: each.column, collapseBelow: each.collapseBelow)
            #expect(abs(got.width - each.fit.width) < 1e-9, "\(each.size) \(each.side) in \(each.column)")
            #expect(got.side.rawValue == each.fit.side, "\(each.size) \(each.side) in \(each.column)")
            #expect(got.wraps == each.fit.wraps, "\(each.size) \(each.side) in \(each.column)")
        }
    }

    @Test("a post's pictures carry their layout")
    func blocks() {
        let blocks = PostBlocks.from("""
        <img src="https://img.example/a.jpg" alt="Oven" class="bd-img-third bd-img-left">\
        <img src="https://img.example/b.jpg" class="bd-img-full"><img src="https://img.example/c.jpg">
        """)
        #expect(blocks == [
            .image(url: URL(string: "https://img.example/a.jpg")!, alt: "Oven",
                   layout: PostPictureLayout(size: .third, side: .left)),
            .image(url: URL(string: "https://img.example/b.jpg")!, alt: "", layout: .whole),
            .image(url: URL(string: "https://img.example/c.jpg")!, alt: ""),
        ])
    }

    private func rows(_ html: String) -> [PostRow] { PostLayout.rows(PostBlocks.from(html)) }
    private let picture = #"<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left">"#

    @Test("text, smaller headings and lists sit beside the picture")
    func beside() throws {
        let rows = rows(
            "<figure>\(picture)<figcaption>Our oven</figcaption></figure><p>One</p><h3>Small</h3>"
                + "<ul><li>A</li></ul><p>Two</p><h2>Next</h2><p>Three</p>"
        )
        #expect(rows.count == 3)
        guard case .picture(let first) = rows.first else { Issue.record("no picture"); return }
        #expect(first.layout == PostPictureLayout(size: .half, side: .left))
        #expect(first.caption.map { String($0.characters) } == "Our oven")
        let kinds = first.beside.map { block -> String in
            switch block {
            case .paragraph: "paragraph"
            case .heading: "heading"
            case .list: "list"
            default: "other"
            }
        }
        #expect(kinds == ["paragraph", "heading", "list", "paragraph"])
        // A section heading starts below it, and so does everything after.
        guard case .block(.heading(2, _)) = rows[1] else { Issue.record("no heading"); return }
        guard case .block(.paragraph) = rows[2] else { Issue.record("no paragraph"); return }
    }

    @Test(
        "a quote, code, a table, a line, a form or another picture starts below it",
        arguments: [
            "<blockquote>Q</blockquote>", "<pre>code</pre>", "<table><tr><td>1</td></tr></table>", "<hr>",
            #"<div class="bd-form-embed bd-form--x"><a href="https://acme.example/f/x">X</a></div>"#,
            #"<img src="https://img.example/b.jpg" class="bd-img-third bd-img-left">"#,
        ]
    )
    func below(_ next: String) {
        let rows = rows("\(picture)\(next)<p>After</p>")
        guard case .picture(let first) = rows.first else { Issue.record("no picture"); return }
        #expect(first.beside.isEmpty)
        #expect(rows.count >= 2)
    }

    @Test("a picture on a line of its own has nothing beside it",
          arguments: ["bd-img-full", "bd-img-half bd-img-center", "bd-img-third"])
    func alone(_ classes: String) {
        let rows = rows(#"<img src="https://img.example/a.jpg" class="\#(classes)"><p>After</p>"#)
        guard case .picture(let first) = rows.first else { Issue.record("no picture"); return }
        #expect(first.beside.isEmpty)
        guard case .block = rows[1] else { Issue.record("no block"); return }
    }

    @Test("two pictures share a row as the SDK says")
    func pairs() throws {
        let fixture = try #require(Self.fixture)
        #expect(fixture.pairs.count >= 10)
        for each in fixture.pairs {
            let first = try #require(PostPictureLayout.from(classes: each.first))
            let second = try #require(PostPictureLayout.from(classes: each.second))
            #expect(first.sharesRow(with: second) == each.shareRow, "\(each)")
        }
        let rows = rows(#"<img src="https://img.example/a.jpg" class="bd-img-quarter bd-img-left"><img src="https://img.example/b.jpg" class="bd-img-three-quarters bd-img-right"><p>After</p>"#)
        #expect(rows.count == 2)
        guard case .pair(let left, let right) = rows.first else { Issue.record("no pair"); return }
        #expect(left.layout.size == .quarter)
        #expect(right.layout.size == .threeQuarters)
        guard case .block = rows[1] else { Issue.record("no block"); return }
    }

    @Test("a picture from before the choice is a row like any other")
    func before() {
        let rows = rows(#"<img src="https://img.example/a.jpg" alt="Old"><p>After</p>"#)
        #expect(rows.first == .block(.image(url: URL(string: "https://img.example/a.jpg")!, alt: "Old")))
        guard case .block = rows[1] else { Issue.record("no block"); return }
    }
}
