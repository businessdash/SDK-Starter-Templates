import Foundation

/// A post cut at its forms: `splitPostForms` from the JavaScript SDK, for HTML
/// that `PostHtml.safe` rebuilt (so it's well nested, with double quotes).
///
/// A form in a post is only a marker, `<div class="bd-form-embed bd-form--SLUG">`
/// with a link in it. One inside a quote or a list stays the link it is there.
enum PostForms {
    enum Part: Equatable {
        case html(String)
        case form(slug: String, name: String, url: String?)
    }

    private static let void: Set<String> = ["br", "hr", "img", "input", "source", "wbr"]
    nonisolated(unsafe) private static let tag = /<(\/?)([a-z][a-z0-9]*)((?:[^>"]|"[^"]*")*)>/
    nonisolated(unsafe) private static let link = /<a\b(?:[^>"]|"[^"]*")*?\shref="([^"]*)"/
    nonisolated(unsafe) private static let classes = /(?:^|\s)class="([^"]*)"/

    static func split(_ html: String) -> [Part] {
        var parts: [Part] = []
        func push(_ piece: Substring) {
            if !piece.allSatisfy(\.isWhitespace) { parts.append(.html(String(piece))) }
        }
        var from = html.startIndex
        var depth = 0
        var open: (start: String.Index, inner: String.Index, attributes: Substring)?
        for match in html.matches(of: tag) {
            let name = String(match.2)
            if void.contains(name) { continue }
            if match.1.isEmpty {
                if depth == 0, name == "div" { open = (match.range.lowerBound, match.range.upperBound, match.3) }
                depth += 1
                continue
            }
            depth = max(0, depth - 1)
            guard depth == 0, let marker = open else { continue }
            if let form = read(marker.attributes, inner: html[marker.inner..<match.range.lowerBound]) {
                push(html[from..<marker.start])
                parts.append(form)
                from = match.range.upperBound
            }
            open = nil
        }
        push(html[from...])
        return parts
    }

    private static func read(_ attributes: Substring, inner: Substring) -> Part? {
        guard let value = attributes.firstMatch(of: classes)?.1 else { return nil }
        let names = decode(String(value)).split(whereSeparator: \.isWhitespace)
        guard names.contains("bd-form-embed"),
              let slug = names.first(where: { $0.hasPrefix("bd-form--") })
              .flatMap({ String($0.dropFirst("bd-form--".count)).removingPercentEncoding }),
              !slug.isEmpty
        else { return nil }
        let name = decode(String(inner.replacing(/<[^>]*>/, with: ""))).split(whereSeparator: \.isWhitespace).joined(separator: " ")
        let url = inner.firstMatch(of: link).map { decode(String($0.1)) }
        let isWeb = url?.lowercased().hasPrefix("http://") == true || url?.lowercased().hasPrefix("https://") == true
        return .form(slug: slug, name: name, url: isWeb ? url : nil)
    }

    /// The entities `PostHtml.safe` writes, and the common ones it keeps.
    private static func decode(_ value: String) -> String {
        [("&nbsp;", " "), ("&lt;", "<"), ("&gt;", ">"), ("&quot;", "\""), ("&#39;", "'"), ("&apos;", "'"), ("&amp;", "&")]
            .reduce(value) { $0.replacingOccurrences(of: $1.0, with: $1.1) }
    }

    /// The post as HTML, with each form drawn in its place. The source on each
    /// submission is the post, so the lead says which one it came from.
    static func render(_ html: String, post: String, bd: BdClient?) async -> String {
        var out = ""
        for part in split(html) {
            switch part {
            case .html(let piece):
                out += "<div class=\"post__body\">\(piece)</div>"
            case .form(let slug, _, _):
                let form = await FormPage.render(slug, bd: bd, options: .init(source: "blog:\(post)"))
                out += "<div class=\"post__form\">\(form)</div>"
            }
        }
        return out
    }
}
