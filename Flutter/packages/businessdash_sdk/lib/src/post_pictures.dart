import 'post_blocks.dart';

/// How much of the column a post's picture takes.
enum PostPictureSize {
  quarter(1 / 4, 'quarter'),
  third(1 / 3, 'third'),
  half(1 / 2, 'half'),
  twoThirds(2 / 3, 'two-thirds'),
  threeQuarters(3 / 4, 'three-quarters'),
  full(1, 'full');

  const PostPictureSize(this.share, this.css);

  /// Its part of the column's width.
  final double share;

  /// Its name in the class: `bd-img-two-thirds`.
  final String css;
}

/// The side a post's picture sits on. [center] has no text beside it.
enum PostPictureSide { left, right, center }

/// The width and side the post editor gave a picture, saved as classes on
/// it: `bd-img-half bd-img-right`. The web lays them out with CSS; an app has
/// none, so it draws the picture with `BdWrappedImage`: its share of
/// the column with the text beside it, or the whole width with the text under
/// it once the column is narrower than [collapseBelow], as on a phone.
///
/// The SDK's `wrappedImageFromClasses` and `fitWrappedImage` are the rules;
/// `wrapped-image-parity.json` holds their answers and the tests replay them.
/// The Swift, Kotlin, React Native and Windows starters read pictures the
/// same way.
class PostPictureLayout {
  const PostPictureLayout(this.size, this.side);

  final PostPictureSize size;
  final PostPictureSide side;

  /// The column width, in logical pixels, below which a picture takes all of
  /// it: 34rem.
  static const collapseBelow = 544.0;

  /// The room between two pictures that fill a row.
  static const rowGap = 20.0;

  /// The whole width of the column with nothing beside it, as `bd-img-full`
  /// asks.
  static const whole =
      PostPictureLayout(PostPictureSize.full, PostPictureSide.center);

  static final _space = RegExp(r'\s+');

  /// The layout saved on a picture. Null when it has no width class, which is
  /// every picture from before the editor had the choice: those show as they
  /// always have.
  static PostPictureLayout? fromClasses(String? classes) {
    final names =
        (classes ?? '').split(_space).where((n) => n.isNotEmpty).toSet();
    PostPictureSize? size;
    for (final each in PostPictureSize.values) {
      if (names.contains('bd-img-${each.css}')) {
        size = each;
        break;
      }
    }
    if (size == null) return null;
    if (size == PostPictureSize.full) return whole;
    var side = PostPictureSide.center;
    for (final each in PostPictureSide.values) {
      if (names.contains('bd-img-${each.name}')) {
        side = each;
        break;
      }
    }
    return PostPictureLayout(size, side);
  }

  /// Whether text can go beside the picture when there's room.
  bool get canWrap =>
      size != PostPictureSize.full && side != PostPictureSide.center;

  /// Whether this picture and the one right after it share a row: this one on
  /// the left, that one on the right, in widths that fit together. Any room
  /// left over stays blank between them.
  bool sharesRow(PostPictureLayout next) =>
      side == PostPictureSide.left &&
      next.side == PostPictureSide.right &&
      size.share + next.size.share <= 1;

  /// Where the picture goes in a column [column] wide.
  PostPictureFit fit(double column, {double collapseBelow = collapseBelow}) {
    final width = column.isFinite && column > 0 ? column : 0.0;
    if (width < collapseBelow || size == PostPictureSize.full) {
      return PostPictureFit(width, PostPictureSide.center, wraps: false);
    }
    return PostPictureFit(width * size.share, side, wraps: side != PostPictureSide.center);
  }

  @override
  bool operator ==(Object other) =>
      other is PostPictureLayout && other.size == size && other.side == side;

  @override
  int get hashCode => Object.hash(size, side);

  @override
  String toString() => 'PostPictureLayout(${size.name}, ${side.name})';
}

/// Where a picture goes in a column: its [width], its [side] (centered on a
/// line of its own), and whether text [wraps] beside it.
class PostPictureFit {
  const PostPictureFit(this.width, this.side, {required this.wraps});

  final double width;
  final PostPictureSide side;
  final bool wraps;

  @override
  bool operator ==(Object other) =>
      other is PostPictureFit &&
      other.width == width &&
      other.side == side &&
      other.wraps == wraps;

  @override
  int get hashCode => Object.hash(width, side, wraps);

  @override
  String toString() => 'PostPictureFit($width, ${side.name}, wraps: $wraps)';
}

/// One row of a post: a block on its own, or a picture with what sits beside
/// it.
sealed class PostRow {
  const PostRow();
}

class PostRowBlock extends PostRow {
  const PostRowBlock(this.block);
  final PostBlock block;
}

/// A picture the writer gave a width and side. [beside] wraps around it when
/// the column has room, and goes under it when it hasn't.
class PostRowPicture extends PostRow {
  const PostRowPicture(this.image, this.layout, this.caption, this.beside);
  final PostImage image;
  final PostPictureLayout layout;

  /// Its own caption, drawn under it.
  final PostCaption? caption;
  final List<PostBlock> beside;
}

/// Two pictures side by side when the column has room, one under the other
/// when it hasn't. Nothing sits beside them.
class PostRowPair extends PostRow {
  const PostRowPair(this.left, this.right);
  final PostRowPicture left;
  final PostRowPicture right;
}

/// Which of a post's blocks sit beside a picture. Text, smaller headings and
/// lists do; a section heading, a quote, a table, code, a line, a form or
/// another picture starts below it, as in the Windows app. A picture on the
/// left and one on the right directly after it share a row when they fit. A picture with no
/// layout of its own is a row like any other block.
class PostLayout {
  const PostLayout._();

  static List<PostRow> rows(List<PostBlock> blocks) {
    final rows = <PostRow>[];
    for (var at = 0; at < blocks.length; at++) {
      final block = blocks[at];
      final layout = block is PostImage ? block.layout : null;
      if (block is! PostImage || layout == null) {
        rows.add(PostRowBlock(block));
        continue;
      }
      final next = at + 1 < blocks.length ? blocks[at + 1] : null;
      final caption = next is PostCaption ? next : null;
      if (caption != null) at++;
      if (next is PostImage) {
        final nextLayout = next.layout;
        if (nextLayout != null && layout.sharesRow(nextLayout)) {
          final after = at + 2 < blocks.length ? blocks[at + 2] : null;
          final nextCaption = after is PostCaption ? after : null;
          rows.add(PostRowPair(
              PostRowPicture(block, layout, null, const []),
              PostRowPicture(next, nextLayout, nextCaption, const [])));
          at += nextCaption == null ? 1 : 2;
          continue;
        }
      }
      final beside = <PostBlock>[];
      while (layout.canWrap &&
          at + 1 < blocks.length &&
          sitsBeside(blocks[at + 1])) {
        beside.add(blocks[++at]);
      }
      rows.add(PostRowPicture(block, layout, caption, beside));
    }
    return rows;
  }

  /// Whether a block may sit beside the picture above it.
  static bool sitsBeside(PostBlock block) => switch (block) {
        PostParagraph() || PostList() || PostCaption() => true,
        PostHeading(:final level) => level > 2,
        _ => false,
      };
}
