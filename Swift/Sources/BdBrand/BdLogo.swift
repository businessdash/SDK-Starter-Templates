import BusinessDashKit
import ImageIO
import Observation
import SwiftUI

/// The business's logo, kept on the device and up to date with the dashboard.
///
/// ```swift
/// BdLogo(.app, client: client)        // the square one
///     .frame(height: 32)
///
/// BdLogo(.company, client: client) {  // your own until there's one to show
///     Image("Logo").resizable().scaledToFit()
/// }
/// ```
///
/// It shows the last logo it saw at once, then checks for a newer one when it
/// appears and each time the app comes to the front, five minutes apart at
/// most. A new logo replaces the old one everywhere it's on screen, with no
/// app update. (The icon on the Home Screen is part of the app and can't
/// change this way: Apple only takes a new one with a new version.)
///
/// It fits the space it's given; set the size with `.frame`.
public struct BdLogo<Placeholder: View>: View {
    private let kind: BdLogoKind
    private let client: BdClient?
    private let logos: BdLogos
    private let placeholder: Placeholder

    @Environment(\.scenePhase) private var scenePhase

    /// - Parameters:
    ///   - client: nil shows the placeholder, for an app with no keys yet.
    ///   - placeholder: until a logo has been seen, or when none is set.
    public init(
        _ kind: BdLogoKind = .company,
        client: BdClient?,
        logos: BdLogos? = nil,
        @ViewBuilder placeholder: () -> Placeholder
    ) {
        self.kind = kind
        self.client = client
        self.logos = logos ?? .shared
        self.placeholder = placeholder()
    }

    public var body: some View {
        Group {
            if let client, let image = logos.image(kind, client: client) {
                image.resizable().scaledToFit()
            } else {
                placeholder
            }
        }
        .task(id: scenePhase) {
            guard let client, scenePhase != .background else { return }
            await logos.refresh(client)
        }
    }
}

extension BdLogo where Placeholder == EmptyView {
    /// Shows nothing until a logo has been seen.
    public init(_ kind: BdLogoKind = .company, client: BdClient?, logos: BdLogos? = nil) {
        self.init(kind, client: client, logos: logos) { EmptyView() }
    }
}

/// The pictures behind every `BdLogo`. Use it for a logo somewhere a `BdLogo`
/// can't go, such as a view that takes an `Image`.
@MainActor
@Observable
public final class BdLogos {
    public static let shared = BdLogos()

    /// Counts changes, so views drawing a logo draw again after one.
    private var version = 0
    @ObservationIgnored private var decoded: [String: Image?] = [:]
    @ObservationIgnored private let cache: BdLogoCache

    public init(cache: BdLogoCache = .shared) {
        self.cache = cache
    }

    /// The logo as last seen, ready to draw, or nil.
    public func image(_ kind: BdLogoKind, client: BdClient) -> Image? {
        _ = version
        let siteID = client.siteID
        let key = "\(siteID)/\(kind.rawValue)"
        if let known = decoded[key] { return known }
        let name = cache.branding(siteID: siteID)?.name ?? "Logo"
        let image = cache.data(for: kind, siteID: siteID)
            .flatMap(Self.decode)
            .map { Image($0, scale: 1, label: Text(verbatim: name)) }
        decoded[key] = .some(image)
        return image
    }

    /// Check for newer logos now. `BdLogo` does this by itself.
    public func refresh(_ client: BdClient, ifOlderThan interval: TimeInterval = 5 * 60) async {
        guard await cache.refresh(client, ifOlderThan: interval) else { return }
        decoded.removeAll()
        version += 1
    }

    /// At most 1,024 pixels across, whatever was uploaded.
    private static func decode(_ data: Data) -> CGImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil) else { return nil }
        return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: 1024
        ] as CFDictionary)
    }
}
