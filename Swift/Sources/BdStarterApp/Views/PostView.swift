import BdBrand
import BdForms
import BusinessDashKit
import SwiftUI

/// One post. Its HTML is read into native blocks (`PostBlocks`, which keeps
/// only the allowlisted tags), so nothing of the raw HTML runs. Liking and
/// commenting need a signed-in customer; signed out, they lead to the
/// Account tab.
///
/// It's laid out from parts (BlogParts.swift): `PostMeta`, `PostBodyView`
/// or `MembersOnly`, `PostCTA`, `PostTags`, `LikeButton` and `PostComments`.
public struct PostView: View {
    @Environment(BdEnvironment.self) private var bd
    @State private var model: PostViewModel

    public init(slug: String) {
        _model = State(initialValue: PostViewModel(slug: slug))
    }

    public var body: some View {
        LoadableView(state: model.state, retry: model.load) { loaded in
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    header(loaded)
                    if let image = loaded.post.imageUrl, !image.isEmpty {
                        RemoteImage(url: image, contentMode: .fit)
                            .clipShape(RoundedRectangle(cornerRadius: 12))
                    }
                    if loaded.paywalled {
                        MembersOnly { bd.tab = .account }
                    } else {
                        PostBodyView(blocks: loaded.blocks, slug: loaded.post.slug)
                    }
                    PostCTA(post: loaded.post)
                    PostTags(tags: loaded.post.tags)
                    Divider()
                    LikeButton(
                        signedIn: model.signedIn,
                        likes: model.likes,
                        liking: model.liking,
                        onToggle: { Task { await model.toggleLike() } },
                        onSignIn: { bd.tab = .account }
                    )
                    comments
                }
                .readablePage()
                .padding()
            }
            .navigationTitle(loaded.post.title)
            // The page shows the title large already.
            #if os(iOS)
            .navigationBarTitleDisplayMode(.inline)
            #endif
            .toolbar {
                if let site = bd.configuration?.siteURL {
                    ToolbarItem(placement: .primaryAction) {
                        ShareLink(item: site.appending(path: "blog/\(loaded.post.slug)"))
                    }
                }
            }
        }
        .task(id: bd.memberSessionToken) {
            model.bind(bd)
            await model.load()
        }
    }

    private func header(_ loaded: PostViewModel.Loaded) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(loaded.post.title).font(.largeTitle.bold())
            PostMeta(post: loaded.post, minutes: loaded.minutes)
        }
    }

    private var comments: some View {
        @Bindable var model = model
        return PostComments(
            comments: model.comments,
            signedIn: model.signedIn,
            draft: $model.draft,
            posting: model.posting,
            note: model.note?.text,
            noteOK: model.note?.ok ?? true,
            onPost: { Task { await model.postComment() } },
            onSignIn: { bd.tab = .account }
        )
    }
}

/// A post's blocks as SwiftUI views. A picture sits at the width and side the
/// writer picked (`BdWrappedImage`), with the text beside it when there's room,
/// as on an iPad or a Mac, and under it when there isn't, as on an iPhone.
public struct PostBodyView: View {
    public let blocks: [PostBlock]
    /// The post's slug: the source of what its forms send, so the lead says
    /// which post it came from.
    public let slug: String
    private let rows: [PostRow]

    @Environment(BdEnvironment.self) private var bd: BdEnvironment?
    @State private var width: CGFloat = 0

    public init(blocks: [PostBlock], slug: String) {
        self.blocks = blocks
        self.slug = slug
        rows = PostLayout.rows(blocks)
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            ForEach(Array(rows.enumerated()), id: \.offset) { _, row in
                switch row {
                case .block(let block):
                    view(for: block)
                case .picture(let picture):
                    let wraps = picture.layout.fit(column: Double(width)).wraps
                    PostPictureView(picture: picture, wraps: wraps)
                    // No room beside it: the text goes on under it as usual.
                    if !wraps {
                        ForEach(Array(picture.beside.enumerated()), id: \.offset) { _, block in
                            view(for: block)
                        }
                    }
                case .pair(let left, let right):
                    if Double(width) >= PostPictureLayout.collapseBelow {
                        HStack(alignment: .top, spacing: 0) {
                            shared(left)
                            Spacer(minLength: 0)
                            shared(right)
                        }
                    } else {
                        PostPictureView(picture: left, wraps: false)
                        PostPictureView(picture: right, wraps: false)
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
    }

    /// One of two pictures in a row, at its share of the column.
    private func shared(_ picture: PostPicture) -> some View {
        PostPictureView(picture: picture, wraps: false, fills: true)
            .frame(width: width * picture.layout.size.share - PostPictureLayout.rowGap / 2)
    }

    @ViewBuilder private func view(for block: PostBlock) -> some View {
        switch block {
        case .heading(let level, let text):
            Text(text).font(level <= 2 ? .title2.bold() : level == 3 ? .title3.bold() : .headline)
                .padding(.top, 6)
        case .paragraph(let text):
            Text(text).lineSpacing(4)
        case .quote(let text):
            Text(text)
                .foregroundStyle(.secondary)
                .padding(.leading, 12)
                .overlay(alignment: .leading) { Rectangle().fill(Color.accentColor).frame(width: 3) }
        case .list(let items):
            VStack(alignment: .leading, spacing: 6) {
                ForEach(Array(items.enumerated()), id: \.offset) { _, item in
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text(item.marker).frame(minWidth: 18, alignment: .trailing).foregroundStyle(.secondary)
                        Text(item.text)
                    }
                    .padding(.leading, CGFloat(item.depth) * 18)
                }
            }
        case .code(let code):
            ScrollView(.horizontal) {
                Text(code).font(.system(.callout, design: .monospaced)).padding(12)
            }
            .background(.quaternary.opacity(0.5), in: RoundedRectangle(cornerRadius: 8))
        case .image(let url, let alt, _):
            AsyncImage(url: url) { image in
                image.resizable().aspectRatio(contentMode: .fit)
            } placeholder: {
                Color.secondary.opacity(0.08).frame(height: 180)
            }
            .clipShape(RoundedRectangle(cornerRadius: 10))
            .accessibilityLabel(alt)
        case .caption(let text):
            Text(text).font(.caption).foregroundStyle(.secondary)
        case .table(let rows):
            ScrollView(.horizontal) {
                Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 8) {
                    ForEach(Array(rows.enumerated()), id: \.offset) { _, row in
                        GridRow {
                            ForEach(Array(row.cells.enumerated()), id: \.offset) { _, cell in
                                Text(cell).fontWeight(row.isHeader ? .semibold : .regular)
                            }
                        }
                    }
                }
                .padding(.vertical, 4)
            }
        case .rule:
            Divider()
        case .form(let form, let name, let url):
            if bd?.configuration != nil {
                BdFormView(slug: form, source: "blog:\(slug)")
                    .bdFormStyle(BdFormStyle(layout: .plain))
                    .environment(\.bdFormScrolls, false)
            } else if let url {
                Link(name, destination: url)
            }
        }
    }
}

/// A picture the writer gave a width and side. With `wraps`, the text that sits
/// beside it goes around it, keeping its looks and links.
struct PostPictureView: View {
    let picture: PostPicture
    let wraps: Bool
    /// All of the width it is given, in a row with another.
    var fills = false

    var body: some View {
        BdWrappedImage(
            wraps ? Self.text(picture.beside) : AttributedString(),
            size: fills ? .full : picture.layout.size.wrapped,
            side: picture.layout.side.wrapped
        ) {
            VStack(spacing: 8) {
                AsyncImage(url: picture.url) { image in
                    image.resizable().aspectRatio(contentMode: .fit)
                } placeholder: {
                    Color.secondary.opacity(0.08).aspectRatio(16 / 9, contentMode: .fit)
                }
                .clipShape(RoundedRectangle(cornerRadius: 10))
                .accessibilityLabel(picture.alt)
                if let caption = picture.caption {
                    Text(caption).font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
                }
            }
        }
    }

    /// The blocks beside a picture as one text: paragraphs, smaller headings
    /// and list items, a blank line apart.
    static func text(_ blocks: [PostBlock]) -> AttributedString {
        var out = AttributedString()
        for (index, block) in blocks.enumerated() {
            if index > 0 { out += AttributedString("\n\n") }
            switch block {
            case .heading(let level, var text):
                text[AttributeScopes.SwiftUIAttributes.FontAttribute.self] = level == 3 ? .title3.bold() : .headline
                out += text
            case .list(let items):
                for (at, item) in items.enumerated() {
                    if at > 0 { out += AttributedString("\n") }
                    let indent = String(repeating: "    ", count: item.depth)
                    out += AttributedString(item.marker.isEmpty ? indent + "   " : indent + item.marker + " ")
                    out += item.text
                }
            case .caption(var text):
                text[AttributeScopes.SwiftUIAttributes.FontAttribute.self] = .caption
                text[AttributeScopes.SwiftUIAttributes.ForegroundColorAttribute.self] = .secondary
                out += text
            case .paragraph(let text):
                out += text
            default:
                break
            }
        }
        return out
    }
}

private extension PostPictureLayout.Size {
    var wrapped: BdWrappedImageSize {
        switch self {
        case .quarter: .quarter
        case .third: .third
        case .half: .half
        case .twoThirds: .twoThirds
        case .threeQuarters: .threeQuarters
        case .full: .full
        }
    }
}

private extension PostPictureLayout.Side {
    var wrapped: BdWrappedImageSide {
        switch self {
        case .left: .leading
        case .right: .trailing
        case .center: .center
        }
    }
}
