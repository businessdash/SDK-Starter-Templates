import Foundation
import SwiftUI
import Testing

@testable import BdStarterApp
@testable import BusinessDashKit

@MainActor
@Suite("Layout on small screens")
struct LayoutTests {
    private func height(_ view: some View, width: CGFloat) -> CGFloat {
        let renderer = ImageRenderer(content: view)
        renderer.proposedSize = ProposedViewSize(width: width, height: nil)
        var height: CGFloat = 0
        renderer.render { size, _ in height = size.height }
        return height
    }

    @Test("An option longer than the row wraps instead of running off the screen")
    func longOption() {
        let name = "Hand-oiled American black walnut with a brass inlay"
        let line = height(FlowLayout { Text("S") }, width: 200)
        #expect(height(FlowLayout { Text(name) }, width: 2000) == line)
        #expect(height(FlowLayout { Text(name) }, width: 200) >= line * 2)
    }

    @Test("A customer reads a plain sentence, not a parser's or a server's message")
    func problems() {
        struct Broken: Error {}
        let plain = "Check your connection and try again."
        #expect(problemText(BdError.decoding(underlying: Broken())) == plain)
        #expect(problemText(BdError.http(status: 500, path: "cart", message: "pg: relation missing")) == plain)
        #expect(problemText(Broken()) == plain)
        #expect(problemText(BdError.http(status: 409, path: "cart", message: "Only 2 left.")) == "Only 2 left.")
    }
}
