import BusinessDashKit
import ImageIO
import SwiftUI
import WidgetKit

/// The shop's products on the Home Screen or the Mac desktop, read with the
/// extension's own copy of the publishable key (its Info.plist).
struct ShopWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "ShopWidget", provider: ShopProvider()) { entry in
            ShopWidgetView(entry: entry)
                .containerBackground(.background, for: .widget)
        }
        .configurationDisplayName("Shop")
        .description("Products from the shop.")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge])
    }
}

struct ShopEntry: TimelineEntry {
    struct Item: Identifiable {
        let id: String
        let name: String
        let price: String
        /// Widgets can't load a picture while drawing, so it comes with the entry.
        let picture: CGImage?
    }

    enum Content {
        case items([Item])
        case message(String)
    }

    let date: Date
    let content: Content

    static let sample = ShopEntry(date: .now, content: .items([
        Item(id: "1", name: "Your first product", price: "$24.00", picture: nil),
        Item(id: "2", name: "Another product", price: "$48.00", picture: nil),
        Item(id: "3", name: "One more", price: "$12.00", picture: nil)
    ]))
}

struct ShopProvider: TimelineProvider {
    func placeholder(in context: Context) -> ShopEntry { .sample }

    func getSnapshot(in context: Context, completion: @escaping @Sendable (ShopEntry) -> Void) {
        // The widget gallery shows the sample, so it never waits on the network.
        if context.isPreview {
            completion(.sample)
        } else {
            Task { completion(await load()) }
        }
    }

    func getTimeline(in context: Context, completion: @escaping @Sendable (Timeline<ShopEntry>) -> Void) {
        Task {
            // iOS and macOS decide the exact time; an hour is a fair ask.
            completion(Timeline(entries: [await load()], policy: .after(.now + 60 * 60)))
        }
    }

    private func load() async -> ShopEntry {
        guard let client = BdConfiguration.fromInfoPlist()?.client else {
            return ShopEntry(date: .now, content: .message("Add your BusinessDash keys to see your products."))
        }
        guard let products = try? await client.storefront.list(limit: 4).products else {
            return ShopEntry(date: .now, content: .message("The shop couldn't be reached."))
        }
        guard !products.isEmpty else {
            return ShopEntry(date: .now, content: .message("No products yet."))
        }
        var items: [ShopEntry.Item] = []
        for product in products {
            items.append(ShopEntry.Item(
                id: product.id,
                name: product.name,
                price: Money.cents(product.cheapestPriceCents),
                picture: await picture(product.imageURL)
            ))
        }
        return ShopEntry(date: .now, content: .items(items))
    }

    /// A small copy: a widget gets about 30 MB of memory in all.
    private func picture(_ url: URL?) async -> CGImage? {
        guard let url, let (data, _) = try? await URLSession.shared.data(from: url),
              let source = CGImageSourceCreateWithData(data as CFData, nil)
        else { return nil }
        return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: 300
        ] as CFDictionary)
    }
}

struct ShopWidgetView: View {
    @Environment(\.widgetFamily) private var family
    let entry: ShopEntry

    var body: some View {
        switch entry.content {
        case .message(let text):
            Text(text)
                .font(.footnote)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        case .items(let items):
            if family == .systemSmall, let first = items.first {
                VStack(alignment: .leading, spacing: 6) {
                    ProductPicture(picture: first.picture)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                    Text(first.name).font(.footnote.weight(.semibold)).lineLimit(1)
                    Text(first.price).font(.footnote).foregroundStyle(.secondary)
                }
            } else {
                VStack(alignment: .leading, spacing: 10) {
                    ForEach(items.prefix(family == .systemLarge ? 4 : 2)) { item in
                        HStack(spacing: 12) {
                            ProductPicture(picture: item.picture)
                                .frame(width: 52, height: 52)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(item.name).font(.subheadline.weight(.semibold)).lineLimit(2)
                                Text(item.price).font(.footnote).foregroundStyle(.secondary)
                            }
                            Spacer(minLength: 0)
                        }
                    }
                    Spacer(minLength: 0)
                }
            }
        }
    }
}

private struct ProductPicture: View {
    let picture: CGImage?

    var body: some View {
        // The picture fills whatever frame it's given without stretching it.
        Rectangle()
            .fill(.quaternary)
            .overlay {
                if let picture {
                    Image(decorative: picture, scale: 1).resizable().scaledToFill()
                } else {
                    Image(systemName: "bag").foregroundStyle(.secondary)
                }
            }
            .clipShape(.rect(cornerRadius: 10))
    }
}

#Preview(as: .systemMedium) {
    ShopWidget()
} timeline: {
    ShopEntry.sample
}
