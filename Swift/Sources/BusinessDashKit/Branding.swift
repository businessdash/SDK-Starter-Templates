import Foundation

/// A business's logos as the dashboard has them now.
public struct BdBranding: Codable, Sendable, Equatable {
    public let siteName: String?
    public let orgName: String?
    /// The website's logo (Site Builder).
    public let logoUrl: String?
    public let faviconUrl: String?
    /// The organization's square picture (Settings → Organization).
    public let orgIcon: String?
    /// The company profile's logo.
    public let companyLogoUrl: String?

    public init(
        siteName: String? = nil, orgName: String? = nil, logoUrl: String? = nil, faviconUrl: String? = nil,
        orgIcon: String? = nil, companyLogoUrl: String? = nil
    ) {
        self.siteName = siteName
        self.orgName = orgName
        self.logoUrl = logoUrl
        self.faviconUrl = faviconUrl
        self.orgIcon = orgIcon
        self.companyLogoUrl = companyLogoUrl
    }

    /// The business's name, for VoiceOver.
    public var name: String? { orgName ?? siteName }

    /// Where a logo is, or the nearest thing to it when that one isn't set.
    /// Only https: a logo drawn in an app shouldn't be changeable on the way.
    public func url(for logo: BdLogoKind) -> URL? {
        let order = switch logo {
        case .app: [orgIcon, faviconUrl, companyLogoUrl, logoUrl]
        case .company: [companyLogoUrl, logoUrl, orgIcon]
        case .website: [logoUrl, companyLogoUrl, orgIcon]
        }
        return order.lazy
            .compactMap { $0.flatMap(URL.init(string:)) }
            .first { $0.scheme?.lowercased() == "https" && $0.host() != nil }
    }
}

public enum BdLogoKind: String, Sendable, CaseIterable, Codable {
    /// The square one, as an app icon is: the organization's picture.
    case app
    /// The company's full logo.
    case company
    /// The website's logo, when a site has its own.
    case website
}

/// Keeps a business's logos on the device and up to date with the dashboard.
///
/// What was last seen is there at once, with no connection too. A check asks
/// Business Dash which logos there are now, downloads the ones that changed,
/// and removes the ones that were taken off. A check that fails changes nothing.
///
/// `BdLogo` (BdBrand) is the view on top of this; use the cache itself for
/// anything else that needs the picture, such as a widget.
public actor BdLogoCache {
    /// A logo is small. Anything bigger is a mistake, and isn't kept.
    static let maxBytes = 5 * 1024 * 1024

    struct Index: Codable {
        struct File: Codable {
            let name: String
            var etag: String?
        }

        var branding: BdBranding
        var checkedAt: Date
        /// By address, so two logos that are the same picture are one file.
        var files: [String: File]
    }

    public static let shared = BdLogoCache()

    private let directory: URL
    private let download: @Sendable (URLRequest) async throws -> (Data, URLResponse)
    private var checks: [String: Task<Bool, Never>] = [:]

    /// - Parameter directory: where the logos are kept. Application Support by
    ///   default rather than Caches, which the system may empty: the logo is
    ///   what an app shows first, connection or not.
    public init(
        directory: URL? = nil,
        download: @escaping @Sendable (URLRequest) async throws -> (Data, URLResponse) = {
            try await URLSession.shared.data(for: $0)
        }
    ) {
        self.directory = directory ?? URL.applicationSupportDirectory.appending(path: "BusinessDash/Logos")
        self.download = download
    }

    // MARK: What's kept

    /// The logos as last seen for a site. Reads the disk, so it's `nonisolated`:
    /// a view can have its picture before its first frame.
    public nonisolated func branding(siteID: String) -> BdBranding? { index(siteID)?.branding }

    /// A logo's picture (PNG, JPEG, WebP…) as last seen, or nil.
    public nonisolated func data(for logo: BdLogoKind, siteID: String) -> Data? {
        guard let index = index(siteID), let url = index.branding.url(for: logo),
              let file = index.files[url.absoluteString]
        else { return nil }
        return try? Data(contentsOf: folder(siteID).appending(path: file.name))
    }

    // MARK: Checking

    /// Bring the kept logos up to date. True when something changed.
    ///
    /// Checks at most once per `interval`; calls made while one is running wait
    /// for it, so ten logos on a screen are one request.
    @discardableResult
    public func refresh(_ client: BdClient, ifOlderThan interval: TimeInterval = 5 * 60) async -> Bool {
        let siteID = client.siteID
        guard !siteID.isEmpty else { return false }
        if let running = checks[siteID] { return await running.value }
        if let last = index(siteID)?.checkedAt, abs(last.timeIntervalSinceNow) < interval { return false }
        let check = Task { await self.check(client) }
        checks[siteID] = check
        defer { checks[siteID] = nil }
        return await check.value
    }

    private func check(_ client: BdClient) async -> Bool {
        let siteID = client.siteID
        let before = index(siteID)
        guard let branding: BdBranding = try? await client.get(client.sitePath("branding")) else { return false }

        let folder = folder(siteID)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        } catch { return false }

        var files: [String: Index.File] = [:]
        var changed = before?.branding != branding
        var complete = true
        for url in Set(BdLogoKind.allCases.compactMap(branding.url(for:))) {
            let kept = before?.files[url.absoluteString]
            switch await fetch(url, kept: kept, into: folder) {
            case .same:
                files[url.absoluteString] = kept
            case .new(let file):
                files[url.absoluteString] = file
                changed = true
            case .failed:
                complete = false
                files[url.absoluteString] = kept
            }
        }
        // A new logo that didn't arrive: keep showing the old one, and ask again.
        if !complete, let before, files.count < Set(BdLogoKind.allCases.compactMap(branding.url(for:))).count {
            files.values.map(\.name).filter { name in !before.files.values.contains { $0.name == name } }
                .forEach { try? FileManager.default.removeItem(at: folder.appending(path: $0)) }
            return false
        }

        // Due again at once when a picture is missing.
        let index = Index(branding: branding, checkedAt: complete ? .now : .distantPast, files: files)
        guard let written = try? JSONEncoder().encode(index),
              (try? written.write(to: folder.appending(path: "index.json"), options: .atomic)) != nil
        else { return false }

        let wanted = Set(files.values.map(\.name))
        for old in before?.files.values.map(\.name) ?? [] where !wanted.contains(old) {
            try? FileManager.default.removeItem(at: folder.appending(path: old))
        }
        return changed
    }

    private enum Fetched {
        case same, failed
        case new(Index.File)
    }

    private func fetch(_ url: URL, kept: Index.File?, into folder: URL) async -> Fetched {
        // Our own validator decides; URLSession's cache would hide a change.
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
        let stillThere = kept.map { FileManager.default.fileExists(atPath: folder.appending(path: $0.name).path) } ?? false
        if stillThere, let etag = kept?.etag { request.setValue(etag, forHTTPHeaderField: "If-None-Match") }
        guard let (data, response) = try? await download(request), let http = response as? HTTPURLResponse else {
            return .failed
        }
        if http.statusCode == 304, stillThere { return .same }
        let type = http.value(forHTTPHeaderField: "Content-Type") ?? ""
        guard http.statusCode == 200, !data.isEmpty, data.count <= Self.maxBytes, type.hasPrefix("image/") else {
            return .failed
        }
        if stillThere, let kept, (try? Data(contentsOf: folder.appending(path: kept.name))) == data { return .same }
        let file = Index.File(name: "\(UUID().uuidString).logo", etag: http.value(forHTTPHeaderField: "ETag"))
        do {
            try data.write(to: folder.appending(path: file.name), options: .atomic)
            return .new(file)
        } catch { return .failed }
    }

    // MARK: Files

    private nonisolated func folder(_ siteID: String) -> URL {
        // A site id is a UUID; anything else can't name a path outside this folder.
        directory.appending(path: siteID.filter { $0.isLetter || $0.isNumber || $0 == "-" })
    }

    private nonisolated func index(_ siteID: String) -> Index? {
        guard let data = try? Data(contentsOf: folder(siteID).appending(path: "index.json")) else { return nil }
        return try? JSONDecoder().decode(Index.self, from: data)
    }
}
