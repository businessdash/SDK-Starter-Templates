import Foundation
import Vapor

/// The business's updates: the posts on its Google Business Profile and any
/// written in the dashboard. They come with the home page's bundle, as
/// `updates.items`, newest first:
/// `{ id, kind, title, body, link, imageUrl, images, postedAt, startsAt, endsAt }`.
/// `kind` is `update`, `offer` or `event`.
///
/// Everything in one was typed by someone, so the page prints it as text and
/// only keeps a link or picture that can't run script. The same rules as
/// `src/bd/updates.rs` in the Rust starter.
enum Updates {
    /// The bundle's updates, in BD's order. One with no words is left out.
    static func cards(_ bundle: JSONValue) -> [UpdateCard] {
        (bundle["updates", "items"]?.arrayValue ?? []).compactMap(card)
    }

    static func card(_ item: JSONValue) -> UpdateCard? {
        guard let body = text(item, "body") else { return nil }
        let pictures = [item.string("imageUrl")] + (item["images"]?.arrayValue ?? []).map(\.stringValue)
        let image = pictures.lazy.compactMap { Reviews.webURL($0?.trimmingCharacters(in: .whitespacesAndNewlines)) }.first
        let kind = Self.kind(text(item, "kind"))
        let posted = Self.date(text(item, "postedAt"))
        let title = text(item, "title")
        let runs = Self.runs(starts: text(item, "startsAt"), ends: text(item, "endsAt"))
        let link = text(item, "link").flatMap(Self.link)
        return UpdateCard(
            hasImage: image != nil,
            image: image ?? "",
            hasMeta: kind != nil || posted != nil,
            hasKind: kind != nil,
            kind: kind ?? "",
            hasPosted: posted != nil,
            posted: posted ?? "",
            hasTitle: title != nil,
            title: title ?? "",
            hasRuns: runs != nil,
            runs: runs ?? "",
            body: body,
            hasLink: link != nil,
            link: link?.href ?? "",
            external: link?.external ?? false
        )
    }

    /// "offer" as "Offer". A plain update needs no label on a page of updates.
    static func kind(_ raw: String?) -> String? {
        guard let kind = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !kind.isEmpty,
              kind.lowercased() != "update"
        else { return nil }
        return kind.prefix(1).uppercased() + kind.dropFirst().lowercased()
    }

    /// "Dec 1, 2026 to Dec 24, 2026", "From Dec 1, 2026" or "Until Dec 24, 2026".
    static func runs(starts: String?, ends: String?) -> String? {
        switch (date(starts), date(ends)) {
        case let (start?, end?) where start == end: start
        case let (start?, end?): "\(start) to \(end)"
        case let (start?, nil): "From \(start)"
        case let (nil, end?): "Until \(end)"
        case (nil, nil): nil
        }
    }

    /// An http(s) address, opened in a new tab, or a path on this site. Never
    /// `javascript:` or the like.
    static func link(_ raw: String) -> (href: String, external: Bool)? {
        let raw = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if let url = Reviews.webURL(raw) { return (url, true) }
        return PaywallAccess.safePath(raw).map { ($0, false) }
    }

    /// "Dec 1, 2026", from an ISO time or a bare date, in UTC.
    static func date(_ iso: String?) -> String? {
        guard let iso = iso?.trimmingCharacters(in: .whitespacesAndNewlines), !iso.isEmpty else { return nil }
        let full = ISO8601DateFormatter()
        full.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let plain = ISO8601DateFormatter()
        let day = ISO8601DateFormatter()
        day.formatOptions = [.withFullDate]
        guard let parsed = full.date(from: iso) ?? plain.date(from: iso) ?? (iso.count == 10 ? day.date(from: iso) : nil)
        else { return nil }
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone(identifier: "UTC")
        formatter.dateFormat = "MMM d, yyyy"
        return formatter.string(from: parsed)
    }

    /// The text at `key`, unless it's blank.
    private static func text(_ item: JSONValue, _ key: String) -> String? {
        guard let value = item.string(key), !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return nil
        }
        return value
    }
}

/// One update, worked out for `updates.leaf`. Leaf can't test for a blank
/// string, so each optional part has its own `has…`.
struct UpdateCard: Content, Equatable {
    let hasImage: Bool
    let image: String
    let hasMeta: Bool
    let hasKind: Bool
    let kind: String
    let hasPosted: Bool
    let posted: String
    let hasTitle: Bool
    let title: String
    let hasRuns: Bool
    let runs: String
    let body: String
    let hasLink: Bool
    let link: String
    /// The link leaves this site, so it opens in a new tab.
    let external: Bool
}
