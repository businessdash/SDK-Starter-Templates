import Foundation

/// The width and side the post editor gave a picture, saved as classes on it:
/// `bd-img-half bd-img-right`. The web lays them out with CSS; an app has none,
/// so it draws the picture with `BdWrappedImage`: a third or half of the column
/// with the text beside it, or the whole width with the text under it once the
/// column is narrower than ``collapseBelow``, as on an iPhone.
///
/// The SDK's `wrappedImageFromClasses` and `fitWrappedImage` are the rules;
/// `wrapped-image-parity.json` holds their answers and the tests replay them.
/// The Kotlin, Flutter, React Native and Windows starters read pictures the
/// same way.
public struct PostPictureLayout: Sendable, Equatable, Hashable {
    /// How much of the column the picture takes.
    public enum Size: String, Sendable, CaseIterable {
        case third, half, full
    }

    /// The side it sits on. `.center` has no text beside it.
    public enum Side: String, Sendable, CaseIterable {
        case left, right, center
    }

    public let size: Size
    public let side: Side

    public init(size: Size, side: Side) {
        self.size = size
        self.side = side
    }

    /// The column width, in points, below which a picture takes all of it: 34rem.
    public static let collapseBelow: Double = 544

    /// The whole width of the column with nothing beside it, as `bd-img-full` asks.
    public static let whole = PostPictureLayout(size: .full, side: .center)

    /// The layout saved on a picture. Nil when it has no width class, which is
    /// every picture from before the editor had the choice: those show as they
    /// always have.
    public static func from(classes: String?) -> PostPictureLayout? {
        let names = Set((classes ?? "").split(whereSeparator: \.isWhitespace).map(String.init))
        guard let size = Size.allCases.first(where: { names.contains("bd-img-\($0.rawValue)") }) else { return nil }
        if size == .full { return whole }
        let side = Side.allCases.first { names.contains("bd-img-\($0.rawValue)") } ?? .center
        return PostPictureLayout(size: size, side: side)
    }

    /// Whether text can go beside the picture when there's room.
    public var canWrap: Bool { size != .full && side != .center }

    /// Where the picture goes in a column `column` wide.
    public func fit(column: Double, collapseBelow: Double = Self.collapseBelow) -> PostPictureFit {
        let width = column.isFinite && column > 0 ? column : 0
        if width < collapseBelow || size == .full {
            return PostPictureFit(width: width, side: .center, wraps: false)
        }
        return PostPictureFit(width: size == .third ? width / 3 : width / 2, side: side, wraps: side != .center)
    }
}

/// Where a picture goes in a column.
public struct PostPictureFit: Sendable, Equatable {
    /// The picture's width.
    public let width: Double
    /// Its side. Centered when it's on a line of its own.
    public let side: PostPictureLayout.Side
    /// Text goes beside it, then on under it.
    public let wraps: Bool

    public init(width: Double, side: PostPictureLayout.Side, wraps: Bool) {
        self.width = width
        self.side = side
        self.wraps = wraps
    }
}

/// A picture the writer gave a width and side, with what sits beside it.
public struct PostPicture: Sendable, Equatable {
    public let url: URL
    public let alt: String
    public let layout: PostPictureLayout
    /// Its own caption, drawn under it.
    public let caption: AttributedString?
    /// Wraps around it when the column has room, and goes under it when it hasn't.
    public let beside: [PostBlock]
}

/// One row of a post: a block on its own, or a picture with what sits beside it.
public enum PostRow: Sendable, Equatable {
    case block(PostBlock)
    case picture(PostPicture)
}

/// Which of a post's blocks sit beside a picture. Text, smaller headings and
/// lists do; a section heading, a quote, a table, code, a line, a form or
/// another picture starts below it, as in the Windows app. A picture with no
/// layout of its own is a row like any other block.
public enum PostLayout {
    public static func rows(_ blocks: [PostBlock]) -> [PostRow] {
        var rows: [PostRow] = []
        var at = 0
        while at < blocks.count {
            guard case .image(let url, let alt, let layout?) = blocks[at] else {
                rows.append(.block(blocks[at]))
                at += 1
                continue
            }
            var caption: AttributedString?
            if at + 1 < blocks.count, case .caption(let text) = blocks[at + 1] {
                caption = text
                at += 1
            }
            var beside: [PostBlock] = []
            while layout.canWrap, at + 1 < blocks.count, sitsBeside(blocks[at + 1]) {
                beside.append(blocks[at + 1])
                at += 1
            }
            rows.append(.picture(PostPicture(url: url, alt: alt, layout: layout, caption: caption, beside: beside)))
            at += 1
        }
        return rows
    }

    /// Whether a block may sit beside the picture above it.
    public static func sitsBeside(_ block: PostBlock) -> Bool {
        switch block {
        case .paragraph, .list, .caption: true
        case .heading(let level, _): level > 2
        default: false
        }
    }
}
