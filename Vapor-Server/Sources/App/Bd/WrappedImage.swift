import Leaf

/// A picture for text to wrap around, in a Leaf view. Put it first, in a box
/// that keeps it inside, with the text after it:
///
///     <div style="display:flow-root">
///       #bdWrappedImage("/oven.jpg", "Our oven", "half", "right")
///       <p>We bake from four in the morning…</p>
///     </div>
///
/// The third value is `quarter`, `third`, `half`, `two-thirds`,
/// `three-quarters` or `full`, the fourth `left`, `right` or `center`; leave them off for half on the right. In a column narrower than
/// 34rem, such as a phone, the picture is full width and the text goes under it.
struct BdWrappedImageTag: UnsafeUnescapedLeafTag {
    func render(_ ctx: LeafContext) throws -> LeafData {
        guard ctx.parameters.count >= 2 else { throw "#bdWrappedImage needs a picture and its description" }
        let values = ctx.parameters.map { $0.string ?? "" }
        return .string(Self.html(
            src: values[0], alt: values[1],
            size: values.count > 2 ? values[2] : "half", side: values.count > 3 ? values[3] : "right"
        ))
    }

    static func html(src: String, alt: String, size: String, side: String) -> String {
        #"<img src="\#(src.htmlEscaped())" alt="\#(alt.htmlEscaped())" loading="lazy" style="\#(css(size: size, side: side))">"#
    }

    static func css(size: String, side: String) -> String {
        let base = "display:block;height:auto;max-width:100%"
        if size == "full" { return "\(base);width:100%;margin:0 0 1.25rem" }
        let shares = ["quarter": "25%", "third": "33.333%", "two-thirds": "66.666%", "three-quarters": "75%"]
        let width = "width:clamp(\(shares[size] ?? "50%"), (34rem - 100%) * 9999, 100%)"
        let gap = "clamp(0px, (100% - 34rem) * 9999, 1.75rem)"
        return switch side {
        case "center": "\(base);\(width);margin:0 auto 1.25rem"
        case "left": "\(base);\(width);float:left;margin:0 \(gap) 1.25rem 0"
        default: "\(base);\(width);float:right;margin:0 0 1.25rem \(gap)"
        }
    }
}
