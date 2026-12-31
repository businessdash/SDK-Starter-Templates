import 'package:businessdash_forms/businessdash_forms.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:flutter/gestures.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';

import 'post_form.dart';

/// A post's body, drawn with Flutter's own text and images from
/// [PostBlocks]: no web view, and nothing in the post's HTML runs. Links
/// are the ones [PostHtml.safe] kept (web, mail and phone).
///
/// A picture sits at the width and side the writer picked ([BdWrappedImage]),
/// with the text beside it when there's room, as on a tablet, and under it
/// when there isn't, as on a phone.
class PostBody extends StatelessWidget {
  const PostBody({super.key, required this.blocks, required this.slug});

  final List<PostBlock> blocks;

  /// The post's slug, which its forms send as their source.
  final String slug;

  @override
  Widget build(BuildContext context) {
    final rows = PostLayout.rows(blocks);
    return LayoutBuilder(builder: (context, constraints) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: 14,
        children: [
          for (final row in rows)
            ...switch (row) {
              PostRowBlock(:final block) => [_PostBlock(block, slug: slug)],
              final PostRowPicture picture =>
                _picture(picture, constraints.maxWidth),
              PostRowPair(:final left, :final right) =>
                _pair(left, right, constraints.maxWidth),
            },
        ],
      );
    });
  }

  /// A picture at the writer's width and side. Without room beside it, the
  /// text that would sit there goes on under it as usual.
  List<Widget> _picture(PostRowPicture picture, double column) {
    final wraps = picture.layout.fit(column).wraps;
    return [
      _PostPicture(picture, wraps: wraps),
      if (!wraps)
        for (final block in picture.beside) _PostBlock(block, slug: slug),
    ];
  }

  /// Two pictures in one row at their shares of the column, or one under the
  /// other when it's narrow.
  List<Widget> _pair(PostRowPicture left, PostRowPicture right, double column) {
    if (column < PostPictureLayout.collapseBelow) {
      return [
        for (final each in [left, right]) _PostPicture(each, wraps: false),
      ];
    }
    return [
      Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          for (final each in [left, right])
            SizedBox(
              width: column * each.layout.size.share -
                  PostPictureLayout.rowGap / 2,
              child: _PostPicture(each, wraps: false, fills: true),
            ),
        ],
      ),
    ];
  }
}

/// One block of a post, on its own.
class _PostBlock extends StatelessWidget {
  const _PostBlock(this.block, {required this.slug});

  final PostBlock block;
  final String slug;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final text = theme.textTheme;
    final muted = theme.hintColor;
    // Wide enough for "10.", at the customer's text size.
    final marker = MediaQuery.textScalerOf(context).scale(26);
    return switch (block) {
      PostHeading(:final level, text: final runs) => Semantics(
          header: true,
          child: _Runs(runs,
              style: switch (level) {
                1 => text.headlineSmall,
                2 => text.titleLarge,
                3 => text.titleMedium,
                _ => text.titleSmall,
              }),
        ),
      PostParagraph(text: final runs) => _Runs(runs, style: text.bodyLarge),
      PostQuote(text: final runs) => DecoratedBox(
          decoration: BoxDecoration(
              border: Border(
                  left:
                      BorderSide(color: theme.colorScheme.primary, width: 3))),
          child: Padding(
            padding: const EdgeInsets.only(left: 12),
            child: _Runs(runs,
                style: text.bodyLarge?.copyWith(fontStyle: FontStyle.italic)),
          ),
        ),
      PostList(:final items) => Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: 6,
          children: [
            for (final item in items)
              Padding(
                padding: EdgeInsets.only(left: 16.0 * item.depth),
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    SizedBox(
                        width: marker,
                        child: Text(item.marker, style: text.bodyLarge)),
                    Expanded(child: _Runs(item.text, style: text.bodyLarge)),
                  ],
                ),
              ),
          ],
        ),
      PostCode(text: final code) => DecoratedBox(
          decoration: BoxDecoration(
            color: theme.colorScheme.surfaceContainerHighest,
            borderRadius: BorderRadius.circular(8),
          ),
          child: SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            padding: const EdgeInsets.all(12),
            child: Text(code,
                style: const TextStyle(fontFamily: 'monospace', fontSize: 13)),
          ),
        ),
      PostImage(:final url, :final alt) => ClipRRect(
          borderRadius: BorderRadius.circular(10),
          child: Image.network(
            url,
            fit: BoxFit.fitWidth,
            semanticLabel: alt.isEmpty ? null : alt,
            excludeFromSemantics: alt.isEmpty,
            errorBuilder: (_, _, _) => const SizedBox.shrink(),
          ),
        ),
      PostCaption(text: final runs) => _Runs(runs,
          style: text.bodySmall?.copyWith(color: muted),
          align: TextAlign.center),
      PostTable(:final rows) => SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          child: Table(
            defaultColumnWidth: const IntrinsicColumnWidth(),
            border: TableBorder.all(color: theme.colorScheme.outlineVariant),
            children: [
              for (final row in rows)
                TableRow(
                  children: [
                    for (final cell in row.cells)
                      Padding(
                        padding: const EdgeInsets.symmetric(
                            horizontal: 10, vertical: 6),
                        child: _Runs(cell,
                            style: row.isHeader
                                ? text.bodyMedium
                                    ?.copyWith(fontWeight: FontWeight.w700)
                                : text.bodyMedium),
                      ),
                  ],
                ),
            ],
          ),
        ),
      PostRule() => const Divider(),
      final PostForm form => PostFormView(form: form, post: slug),
    };
  }
}

/// A picture the writer gave a width and side, drawn with [BdWrappedImage].
/// With [wraps], the text that sits beside it goes around it, keeping its
/// looks and links.
class _PostPicture extends StatefulWidget {
  const _PostPicture(this.row, {required this.wraps, this.fills = false});

  final PostRowPicture row;
  final bool wraps;

  /// All of the width it is given, in a row with another.
  final bool fills;

  @override
  State<_PostPicture> createState() => _PostPictureState();
}

class _PostPictureState extends State<_PostPicture> {
  final _taps = <TapGestureRecognizer>[];

  /// The picture's width over its height, once it has loaded.
  double _ratio = 16 / 9;
  ImageStream? _stream;
  late final _listener = ImageStreamListener(
    (info, _) {
      final width = info.image.width, height = info.image.height;
      info.dispose();
      if (mounted && width > 0 && height > 0) {
        setState(() => _ratio = width / height);
      }
    },
    // A picture that won't load keeps the shape it has; the picture itself
    // shows nothing.
    onError: (_, _) {},
  );

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _measure();
  }

  @override
  void didUpdateWidget(_PostPicture old) {
    super.didUpdateWidget(old);
    if (old.row.image.url != widget.row.image.url) _measure();
  }

  void _measure() {
    final stream = NetworkImage(widget.row.image.url)
        .resolve(createLocalImageConfiguration(context));
    if (stream.key == _stream?.key) return;
    _stream?.removeListener(_listener);
    _stream = stream..addListener(_listener);
  }

  @override
  void dispose() {
    _stream?.removeListener(_listener);
    _clear();
    super.dispose();
  }

  void _clear() {
    for (final tap in _taps) {
      tap.dispose();
    }
    _taps.clear();
  }

  @override
  Widget build(BuildContext context) {
    _clear();
    final theme = Theme.of(context);
    final text = theme.textTheme;
    final row = widget.row;
    final caption = row.caption;
    final linkColor = theme.colorScheme.primary;
    return BdWrappedImage(
      image: ClipRRect(
        borderRadius: BorderRadius.circular(10),
        child: Image.network(
          row.image.url,
          fit: BoxFit.cover,
          semanticLabel: row.image.alt.isEmpty ? null : row.image.alt,
          excludeFromSemantics: row.image.alt.isEmpty,
          errorBuilder: (_, _, _) => const SizedBox.shrink(),
        ),
      ),
      aspectRatio: _ratio,
      textSpan: widget.wraps ? _beside(context, row.beside) : null,
      size: switch (widget.fills ? PostPictureSize.full : row.layout.size) {
        PostPictureSize.quarter => BdWrappedImageSize.quarter,
        PostPictureSize.third => BdWrappedImageSize.third,
        PostPictureSize.half => BdWrappedImageSize.half,
        PostPictureSize.twoThirds => BdWrappedImageSize.twoThirds,
        PostPictureSize.threeQuarters => BdWrappedImageSize.threeQuarters,
        PostPictureSize.full => BdWrappedImageSize.full,
      },
      side: switch (row.layout.side) {
        PostPictureSide.left => BdWrappedImageSide.start,
        PostPictureSide.right => BdWrappedImageSide.end,
        PostPictureSide.center => BdWrappedImageSide.center,
      },
      style: text.bodyLarge,
      caption: caption == null
          ? null
          : TextSpan(children: [
              for (final run in caption.text) _span(run, linkColor, _open),
            ]),
      captionStyle: text.bodySmall?.copyWith(color: theme.hintColor),
    );
  }

  /// The blocks beside the picture as one text: paragraphs, smaller headings
  /// and list items, a blank line apart.
  InlineSpan _beside(BuildContext context, List<PostBlock> blocks) {
    final theme = Theme.of(context);
    final text = theme.textTheme;
    final linkColor = theme.colorScheme.primary;
    final spans = <InlineSpan>[];
    void runs(List<PostRun> runs, [TextStyle? look]) => spans.add(TextSpan(
          style: look,
          children: [
            for (final run in runs) _span(run, linkColor, _open),
          ],
        ));
    for (final (index, block) in blocks.indexed) {
      if (index > 0) spans.add(const TextSpan(text: '\n\n'));
      switch (block) {
        case PostHeading(:final level, text: final words):
          runs(words, level == 3 ? text.titleMedium : text.titleSmall);
        case PostList(:final items):
          for (final (at, item) in items.indexed) {
            if (at > 0) spans.add(const TextSpan(text: '\n'));
            final indent = '    ' * item.depth;
            spans.add(TextSpan(
                text: item.marker.isEmpty
                    ? '$indent   '
                    : '$indent${item.marker} '));
            runs(item.text);
          }
        case PostCaption(text: final words):
          runs(words, text.bodySmall?.copyWith(color: theme.hintColor));
        case PostParagraph(text: final words):
          runs(words);
        default:
          break;
      }
    }
    return TextSpan(children: spans);
  }

  TapGestureRecognizer _open(String link) {
    final tap = TapGestureRecognizer()
      ..onTap = () =>
          launchUrl(Uri.parse(link), mode: LaunchMode.externalApplication);
    _taps.add(tap);
    return tap;
  }
}

/// One run in its own look. A linked run opens its link.
TextSpan _span(PostRun run, Color linkColor,
        TapGestureRecognizer Function(String link) open) =>
    TextSpan(
      text: run.text,
      recognizer: run.link == null ? null : open(run.link!),
      style: TextStyle(
        fontWeight: run.bold ? FontWeight.w700 : null,
        fontStyle: run.italic ? FontStyle.italic : null,
        fontFamily: run.code ? 'monospace' : null,
        color: run.link != null ? linkColor : null,
        decoration: TextDecoration.combine([
          if (run.strike) TextDecoration.lineThrough,
          if (run.link != null) TextDecoration.underline,
        ]),
      ),
    );

/// Styled runs of text; linked runs open in the browser or the mail / phone
/// app.
class _Runs extends StatefulWidget {
  const _Runs(this.runs, {this.style, this.align = TextAlign.start});

  final List<PostRun> runs;
  final TextStyle? style;
  final TextAlign align;

  @override
  State<_Runs> createState() => _RunsState();
}

class _RunsState extends State<_Runs> {
  final _taps = <TapGestureRecognizer>[];

  @override
  void dispose() {
    _clear();
    super.dispose();
  }

  void _clear() {
    for (final tap in _taps) {
      tap.dispose();
    }
    _taps.clear();
  }

  TapGestureRecognizer _open(String link) {
    final tap = TapGestureRecognizer()
      ..onTap = () =>
          launchUrl(Uri.parse(link), mode: LaunchMode.externalApplication);
    _taps.add(tap);
    return tap;
  }

  @override
  Widget build(BuildContext context) {
    _clear();
    final linkColor = Theme.of(context).colorScheme.primary;
    return Text.rich(
      TextSpan(
        style: widget.style,
        children: [
          for (final run in widget.runs) _span(run, linkColor, _open),
        ],
      ),
      textAlign: widget.align,
    );
  }
}
