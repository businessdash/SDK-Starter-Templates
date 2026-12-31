import 'package:flutter/widgets.dart';

/// How much of the width a [BdWrappedImage]'s picture takes.
enum BdWrappedImageSize {
  quarter(1 / 4),
  third(1 / 3),
  half(1 / 2),
  twoThirds(2 / 3),
  threeQuarters(3 / 4),
  full(1);

  const BdWrappedImageSize(this.fraction);
  final double fraction;
}

/// Where the picture sits. [center] has no text beside it.
enum BdWrappedImageSide { start, end, center }

/// A picture with text wrapped around it: beside the picture first, then the
/// full width once it's past the bottom.
///
/// ```dart
/// BdWrappedImage(
///   image: Image.asset('assets/oven.jpg', fit: BoxFit.cover, semanticLabel: 'Our oven'),
///   aspectRatio: 3 / 2,
///   text: 'We bake from four in the morning…',
/// )
/// ```
///
/// With less room than [collapseBelow], such as on a phone, the picture is
/// full width and the text goes under it. For words with looks of their own,
/// such as bold, a small heading or a link, give [textSpan] in place of
/// [text]. With no words it's the picture alone. A [caption] goes under the
/// picture, beside the words.
class BdWrappedImage extends StatelessWidget {
  const BdWrappedImage({
    super.key,
    required this.image,
    required this.aspectRatio,
    this.text = '',
    this.textSpan,
    this.size = BdWrappedImageSize.half,
    this.side = BdWrappedImageSide.end,
    this.style,
    this.caption,
    this.captionStyle,
    this.collapseBelow = 544,
  });

  final Widget image;

  /// The picture's width over its height.
  final double aspectRatio;
  final String text;

  /// The words as spans, each with its own style and taps. Used in place of
  /// [text] when given.
  final InlineSpan? textSpan;
  final BdWrappedImageSize size;
  final BdWrappedImageSide side;

  /// Over the text style around it.
  final TextStyle? style;

  /// Words under the picture, centered at its width.
  final InlineSpan? caption;

  /// Over the text style around it, for the [caption].
  final TextStyle? captionStyle;
  final double collapseBelow;

  static const _gap = 24.0;
  static const _below = 12.0;
  static const _captionGap = 8.0;

  @override
  Widget build(BuildContext context) {
    final style = DefaultTextStyle.of(context).style.merge(this.style);
    final scaler = MediaQuery.textScalerOf(context);
    final direction = Directionality.of(context);
    final span = textSpan;
    final plain =
        span == null ? text : span.toPlainText(includeSemanticsLabels: false);
    // The words from [from] up to [to].
    Widget words(int from, int to) => span == null
        ? Text(text.substring(from, to),
            style: style, textAlign: TextAlign.start)
        : Text.rich(_slice(span, from, to),
            style: style, textAlign: TextAlign.start);

    return LayoutBuilder(builder: (context, constraints) {
      final width = constraints.maxWidth;
      final roomy = width >= collapseBelow;
      final pictureWidth = roomy ? width * size.fraction : width;
      final captionLook =
          DefaultTextStyle.of(context).style.merge(captionStyle);
      final caption = this.caption;
      final picture = SizedBox(
        width: pictureWidth,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            SizedBox(
                width: pictureWidth,
                height: pictureWidth / aspectRatio,
                child: image),
            if (caption != null) ...[
              const SizedBox(height: _captionGap),
              Text.rich(caption,
                  style: captionLook, textAlign: TextAlign.center),
            ],
          ],
        ),
      );

      if (!roomy ||
          size == BdWrappedImageSize.full ||
          side == BdWrappedImageSide.center) {
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          mainAxisSize: MainAxisSize.min,
          children: [
            Center(child: picture),
            if (plain.isNotEmpty) ...[
              const SizedBox(height: _below),
              words(0, plain.length),
            ],
          ],
        );
      }

      final at = _break(
        TextPainter(
          text:
              TextSpan(style: style, children: [span ?? TextSpan(text: text)]),
          textDirection: direction,
          textScaler: scaler,
          locale: Localizations.maybeLocaleOf(context),
        ),
        width: width - pictureWidth - _gap,
        height: pictureWidth / aspectRatio +
            _captionHeight(
                caption, captionLook, pictureWidth, scaler, direction) +
            _below,
      );
      // The words beside the picture end, and those under it start, at the
      // break with the spaces around it left out.
      final besideEnd =
          at == null ? plain.length : plain.substring(0, at).trimRight().length;
      final belowStart = at == null
          ? plain.length
          : plain.length - plain.substring(at).trimLeft().length;
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              if (side == BdWrappedImageSide.start) ...[
                picture,
                const SizedBox(width: _gap),
              ],
              Expanded(child: words(0, besideEnd)),
              if (side == BdWrappedImageSide.end) ...[
                const SizedBox(width: _gap),
                picture,
              ],
            ],
          ),
          if (belowStart < plain.length) words(belowStart, plain.length),
        ],
      );
    });
  }

  /// The caption's height under a picture [width] wide, with the gap above it.
  double _captionHeight(InlineSpan? caption, TextStyle style, double width,
      TextScaler scaler, TextDirection direction) {
    if (caption == null) return 0;
    final painter = TextPainter(
      text: TextSpan(style: style, children: [caption]),
      textAlign: TextAlign.center,
      textDirection: direction,
      textScaler: scaler,
    )..layout(maxWidth: width);
    final height = painter.height;
    painter.dispose();
    return _captionGap + height;
  }

  /// Where the words part: the lines that start above [height] go beside the
  /// picture, the rest under it. Null when they all fit beside it.
  int? _break(TextPainter painter,
      {required double width, required double height}) {
    painter.layout(maxWidth: width);
    var top = 0.0;
    var at = 0;
    for (final line in painter.computeLineMetrics()) {
      if (top >= height) {
        painter.dispose();
        return at;
      }
      final here =
          painter.getPositionForOffset(Offset(0, top + line.height / 2));
      at = painter.getLineBoundary(here).end;
      top += line.height;
    }
    painter.dispose();
    return null;
  }
}

/// The part of [span] from [from] up to [to], counted in the characters of
/// its plain text, each piece with its own style and taps. A widget in the
/// text counts as one character.
InlineSpan _slice(InlineSpan span, int from, int to) {
  var at = 0;
  InlineSpan? cut(InlineSpan span) {
    if (span is! TextSpan) {
      final here = at++;
      return here >= from && here < to ? span : null;
    }
    final own = span.text ?? '';
    final start = at;
    at += own.length;
    final text = own.substring(
        (from - start).clamp(0, own.length), (to - start).clamp(0, own.length));
    final children = (span.children ?? const <InlineSpan>[])
        .map(cut)
        .whereType<InlineSpan>()
        .toList();
    if (text.isEmpty && children.isEmpty) return null;
    return TextSpan(
      text: text.isEmpty ? null : text,
      children: children.isEmpty ? null : children,
      style: span.style,
      recognizer: span.recognizer,
      mouseCursor: span.mouseCursor,
      onEnter: span.onEnter,
      onExit: span.onExit,
      locale: span.locale,
      spellOut: span.spellOut,
    );
  }

  return cut(span) ?? const TextSpan();
}
