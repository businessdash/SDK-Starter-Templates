import Foundation
import Testing
@testable import App

/// Replays `post-forms-parity.json`: a post's safe HTML, and where the SDK's
/// `splitPostForms` cuts it. The Laravel and Phoenix starters replay the same file.
struct PostFormsParityTests {
    struct Fixture: Decodable {
        struct Part: Decodable { let kind: String; let html, slug, name, url: String? }
        struct Case: Decodable { let input: String; let parts: [Part] }
        let cases: [Case]
    }

    @Test func cutsWhereTheSDKDoes() throws {
        let url = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("Fixtures/post-forms-parity.json")
        let cases = try JSONDecoder().decode(Fixture.self, from: Data(contentsOf: url)).cases
        #expect(!cases.isEmpty)
        for item in cases {
            let want: [PostForms.Part] = item.parts.map {
                $0.kind == "html" ? .html($0.html ?? "") : .form(slug: $0.slug ?? "", name: $0.name ?? "", url: $0.url)
            }
            #expect(PostForms.split(item.input) == want, "\(item.input)")
        }
    }
}
