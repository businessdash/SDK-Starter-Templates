import BusinessDashKit
import Foundation
import SwiftUI
import Testing

@testable import BdStarterApp

@Suite("A post's pictures in the app")
struct PostPictureTests {
    private let html = #"<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left">"#
        + "<p>We bake from <strong>four</strong>.</p><h3>Small</h3><ul><li>Rye</li></ul><p>See <a href=\"https://acme.example/menu\">the menu</a></p><h2>Next</h2>"

    @Test("the text beside a picture is one text, a blank line between its parts")
    func besideText() throws {
        guard case .picture(let picture) = PostLayout.rows(PostBlocks.from(html)).first else {
            Issue.record("no picture")
            return
        }
        let text = PostPictureView.text(picture.beside)
        #expect(String(text.characters) == "We bake from four.\n\nSmall\n\n• Rye\n\nSee the menu")
        // Bold words and links keep their looks beside the picture.
        #expect(text.runs.contains { $0.inlinePresentationIntent == .stronglyEmphasized })
        #expect(text.runs.compactMap(\.link) == [URL(string: "https://acme.example/menu")!])
    }

    @Test("the text wraps in a tablet's column, not a phone's")
    func narrow() throws {
        guard case .picture(let picture) = PostLayout.rows(PostBlocks.from(html)).first else {
            Issue.record("no picture")
            return
        }
        #expect(!picture.layout.fit(column: 390).wraps)
        #expect(picture.layout.fit(column: 800).wraps)
    }
}
