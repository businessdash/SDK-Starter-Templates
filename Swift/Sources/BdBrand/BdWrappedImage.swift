import CoreText
import SwiftUI

/// How much of the width a `BdWrappedImage`'s picture takes.
public enum BdWrappedImageSize: Sendable {
    case quarter, third, half, twoThirds, threeQuarters, full
}

/// Where the picture sits. `.center` has no text beside it.
public enum BdWrappedImageSide: Sendable {
    case leading, trailing, center
}

/// A picture with text wrapped around it: beside the picture first, then the
/// full width once it's past the bottom.
///
/// ```swift
/// BdWrappedImage("We bake from four in the morning…", size: .half, side: .trailing) {
///     Image("Oven").resizable().scaledToFit()
/// }
/// ```
///
/// With less room than `collapseBelow`, such as on an iPhone, the picture is
/// full width and the text goes under it. Set the font with `font:`, so the
/// text is measured in the one it's drawn in. The picture has to know its own
/// shape: `.scaledToFit()`, or `.aspectRatio` on one that's still loading.
///
/// Words with looks of their own (bold, a link, a small heading in a SwiftUI
/// `font`) go in as an `AttributedString`, and keep them on both sides of the
/// picture's bottom. With no words it's the picture alone.
public struct BdWrappedImage<Picture: View>: View {
    private let text: AttributedString
    private let size: BdWrappedImageSize
    private let side: BdWrappedImageSide
    private let font: Font
    private let collapseBelow: CGFloat
    private let picture: Picture

    @Environment(\.fontResolutionContext) private var fontContext
    @State private var width: CGFloat = 0
    @State private var pictureHeight: CGFloat = 0

    public init(
        _ text: String,
        size: BdWrappedImageSize = .half,
        side: BdWrappedImageSide = .trailing,
        font: Font = .body,
        collapseBelow: CGFloat = 544,
        @ViewBuilder picture: () -> Picture
    ) {
        self.init(
            AttributedString(text), size: size, side: side, font: font, collapseBelow: collapseBelow, picture: picture
        )
    }

    public init(
        _ text: AttributedString,
        size: BdWrappedImageSize = .half,
        side: BdWrappedImageSide = .trailing,
        font: Font = .body,
        collapseBelow: CGFloat = 544,
        @ViewBuilder picture: () -> Picture
    ) {
        self.text = text
        self.size = size
        self.side = side
        self.font = font
        self.collapseBelow = collapseBelow
        self.picture = picture()
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            // As wide as there's room for, whatever is inside.
            Color.clear.frame(maxWidth: .infinity).frame(height: 0)
                .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
            if wraps {
                let parts = WrappedText.split(
                    text, measured: measured(text),
                    width: width - pictureWidth - Self.gap, height: pictureHeight + Self.below
                )
                HStack(alignment: .top, spacing: Self.gap) {
                    if side == .leading { sizedPicture }
                    words(parts.beside)
                    if side == .trailing { sizedPicture }
                }
                if !parts.below.characters.isEmpty { words(parts.below) }
            } else if text.characters.isEmpty {
                sizedPicture.frame(maxWidth: .infinity)
            } else {
                sizedPicture
                    .frame(maxWidth: .infinity)
                    .padding(.bottom, Self.below)
                words(text)
            }
        }
    }

    private static var gap: CGFloat { 24 }
    private static var below: CGFloat { 12 }

    private var isRoomy: Bool { width >= collapseBelow }
    private var wraps: Bool { isRoomy && size != .full && side != .center }
    private var pictureWidth: CGFloat {
        guard isRoomy else { return width }
        return switch size {
        case .quarter: width / 4
        case .third: width / 3
        case .half: width / 2
        case .twoThirds: width * 2 / 3
        case .threeQuarters: width * 3 / 4
        case .full: width
        }
    }

    private var sizedPicture: some View {
        picture
            .frame(width: pictureWidth)
            // As tall as its width makes it, never squeezed to fit the text. The
            // text parts by this height, so a height that followed the text back
            // would go round forever.
            .fixedSize(horizontal: false, vertical: true)
            .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { pictureHeight = $0 }
    }

    private func words(_ text: AttributedString) -> some View {
        Text(text)
            .font(font)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// The text with each run in the font it's drawn in, to measure it by.
    private func measured(_ text: AttributedString) -> NSAttributedString {
        let base = font.resolve(in: fontContext).ctFont
        let out = NSMutableAttributedString(string: String(text.characters))
        for run in text.runs {
            var face = run[AttributeScopes.SwiftUIAttributes.FontAttribute.self]?.resolve(in: fontContext).ctFont ?? base
            if let intent = run.inlinePresentationIntent {
                if intent.contains(.code) {
                    face = CTFontCreateUIFontForLanguage(.userFixedPitch, CTFontGetSize(face), nil) ?? face
                }
                var traits: CTFontSymbolicTraits = []
                if intent.contains(.stronglyEmphasized) { traits.insert(.traitBold) }
                if intent.contains(.emphasized) { traits.insert(.traitItalic) }
                if !traits.isEmpty {
                    face = CTFontCreateCopyWithSymbolicTraits(face, 0, nil, traits, traits) ?? face
                }
            }
            out.addAttribute(
                NSAttributedString.Key(kCTFontAttributeName as String), value: face, range: NSRange(run.range, in: text)
            )
        }
        return out
    }
}

/// Where the text parts: the lines that start above `height` go beside the
/// picture, the rest under it.
enum WrappedText {
    static func split(
        _ text: String, font: CTFont, width: CGFloat, height: CGFloat
    ) -> (beside: String, below: String) {
        let attributed = NSAttributedString(
            string: text, attributes: [NSAttributedString.Key(kCTFontAttributeName as String): font]
        )
        let parts = split(AttributedString(text), measured: attributed, width: width, height: height)
        return (String(parts.beside.characters), String(parts.below.characters))
    }

    /// The same, keeping each part's looks and links. `measured` is the text
    /// with the fonts it's drawn in.
    static func split(
        _ text: AttributedString, measured: NSAttributedString, width: CGFloat, height: CGFloat
    ) -> (beside: AttributedString, below: AttributedString) {
        guard let end = end(of: measured, width: width, height: height),
              let cut = Range(NSRange(location: 0, length: end), in: text)?.upperBound
        else { return (text, AttributedString()) }
        return (trimmed(text[..<cut]), trimmed(text[cut...]))
    }

    /// Where the lines that start at or below `height` begin, in UTF-16 units.
    /// Nil when they all start above it.
    private static func end(of text: NSAttributedString, width: CGFloat, height: CGFloat) -> Int? {
        let length = text.length
        guard width > 0, height > 0, length > 0 else { return nil }
        let setter = CTTypesetterCreateWithAttributedString(text)
        var end = 0
        var top: CGFloat = 0
        while top < height, end < length {
            let count = max(1, CTTypesetterSuggestLineBreak(setter, end, Double(width)))
            let line = CTTypesetterCreateLine(setter, CFRange(location: end, length: count))
            var ascent: CGFloat = 0, descent: CGFloat = 0, leading: CGFloat = 0
            CTLineGetTypographicBounds(line, &ascent, &descent, &leading)
            top += max(1, ascent + descent + leading)
            end += count
        }
        guard end < length else { return nil }
        // Never through the middle of one character.
        return (text.string as NSString).rangeOfComposedCharacterSequence(at: end).location
    }

    private static func trimmed(_ text: AttributedSubstring) -> AttributedString {
        let characters = text.characters
        var start = characters.startIndex
        var end = characters.endIndex
        while start < end, characters[start].isWhitespace { start = characters.index(after: start) }
        while end > start, characters[characters.index(before: end)].isWhitespace {
            end = characters.index(before: end)
        }
        return AttributedString(text[start..<end])
    }
}
