#if os(macOS)
import AppKit
#endif
import CoreText
import SwiftUI
import Testing

@testable import BdBrand

@Suite("A picture with text wrapped around it")
struct WrappedImageTests {
    private let font = CTFontCreateWithName("Helvetica" as CFString, 16, nil)
    private let text = Array(repeating: "We bake from four in the morning.", count: 45).joined(separator: " ")

    @Test("fills the space beside the picture, then goes on underneath, losing nothing")
    func splits() {
        let parts = WrappedText.split(text, font: font, width: 300, height: 100)
        #expect(!parts.beside.isEmpty && !parts.below.isEmpty)
        #expect(parts.beside + " " + parts.below == text)
        let taller = WrappedText.split(text, font: font, width: 300, height: 200)
        #expect(taller.beside.count > parts.beside.count)
    }

    @Test("short text stays beside the picture")
    func short() {
        let parts = WrappedText.split("Hello there.", font: font, width: 300, height: 100)
        #expect(parts.beside == "Hello there." && parts.below.isEmpty)
    }

    @Test("words with their own looks and links keep them on both sides of the break")
    func styled() {
        var bold = AttributedString(text)
        bold.inlinePresentationIntent = .stronglyEmphasized
        var link = AttributedString(" Read more.")
        link.link = URL(string: "https://example.com/more")
        let words = AttributedString(text + " ") + bold + link
        let measured = NSAttributedString(
            string: String(words.characters),
            attributes: [NSAttributedString.Key(kCTFontAttributeName as String): font]
        )
        let parts = WrappedText.split(words, measured: measured, width: 300, height: 400)
        #expect(!parts.beside.characters.isEmpty && !parts.below.characters.isEmpty)
        #expect(String(parts.beside.characters) + " " + String(parts.below.characters) == String(words.characters))
        // The bold words and the link are under the picture, as they were.
        #expect(parts.below.runs.contains { $0.inlinePresentationIntent == .stronglyEmphasized })
        #expect(parts.below.runs.compactMap(\.link) == [URL(string: "https://example.com/more")!])
        #expect(parts.beside.runs.allSatisfy { $0.link == nil })
    }

    @Test("a character made of several parts isn't cut")
    func emoji() {
        let family = String(repeating: "👨‍👩‍👧‍👦", count: 60)
        let parts = WrappedText.split(family, font: font, width: 100, height: 40)
        #expect(parts.beside + parts.below == family)
        #expect(Set(parts.beside).count == 1 && Set(parts.below).count == 1)
    }

    #if os(macOS)
    @Test("under the picture in a narrow space, beside it in a wide one")
    @MainActor func layout() async throws {
        // In a window, because the view measures itself before it settles.
        func height(_ width: CGFloat, _ text: String, window tall: CGFloat = 2000) async throws -> CGFloat {
            let view = BdWrappedImage(text) { Color.blue.aspectRatio(2, contentMode: .fit) }.frame(width: width)
                .background(.white).environment(\.colorScheme, .light)
            let host = NSHostingView(rootView: view)
            let window = NSWindow(
                contentRect: CGRect(x: 0, y: 0, width: width, height: tall),
                styleMask: .borderless, backing: .buffered, defer: false
            )
            window.isReleasedWhenClosed = false
            window.contentView = host
            defer { window.close() }
            for _ in 0..<10 {
                host.layoutSubtreeIfNeeded()
                try await Task.sleep(for: .milliseconds(20))
            }
            if let folder = ProcessInfo.processInfo.environment["BD_SNAPSHOTS"],
                let bitmap = host.bitmapImageRepForCachingDisplay(in: host.bounds)
            {
                host.cacheDisplay(in: host.bounds, to: bitmap)
                try bitmap.representation(using: .png, properties: [:])?
                    .write(to: URL(filePath: folder).appending(path: "wrapped-\(Int(width)).png"))
            }
            return host.fittingSize.height
        }
        let narrow = try await height(360, text)
        let wide = try await height(900, text)
        // Narrow: a 180pt picture, then all the text. Wide: 225pt of picture
        // with the text beside it, and less than the picture and text stacked.
        #expect(narrow > 180 + 200)
        #expect(wide >= 225 && wide < narrow)
        // Settles with too little room as well. It once shrank the picture to
        // fit the text, moved the text to fit the picture, and never stopped.
        for tall in [100, 240, 300] as [CGFloat] {
            #expect(try await height(900, text, window: tall) == wide)
            _ = try await height(700, text + text, window: tall)
        }
    }
    #endif
}
