package app.bd

/**
 * The width and side the post editor gave a picture, saved as classes on it:
 * `bd-img-half bd-img-right`. The web lays them out with CSS; an app has
 * none, so it draws the picture with `BdWrappedImage`: its share of the
 * column with the text beside it, or the whole width with the text under it
 * once the column is narrower than [COLLAPSE_BELOW], as on a phone.
 *
 * The SDK's `wrappedImageFromClasses` and `fitWrappedImage` are the rules;
 * `wrapped-image-parity.json` holds their answers and the tests replay them.
 * The Swift, Flutter, React Native and Windows starters read pictures the
 * same way.
 */
public data class PostPictureLayout(val size: Size, val side: Side) {
    /** How much of the column the picture takes. */
    public enum class Size(
        /** Its part of the column's width. */
        public val share: Double,
        /** Its name in the class: `bd-img-two-thirds`. */
        public val css: String,
    ) {
        Quarter(1 / 4.0, "quarter"),
        Third(1 / 3.0, "third"),
        Half(1 / 2.0, "half"),
        TwoThirds(2 / 3.0, "two-thirds"),
        ThreeQuarters(3 / 4.0, "three-quarters"),
        Full(1.0, "full"),
    }

    /** The side it sits on. [Center] has no text beside it. */
    public enum class Side { Left, Right, Center }

    /** Whether text can go beside the picture when there's room. */
    public val canWrap: Boolean get() = size != Size.Full && side != Side.Center

    /**
     * Whether this picture and the one right after it share a row: this one on
     * the left, that one on the right, in widths that fit together. Any room
     * left over stays blank between them.
     */
    public fun sharesRow(next: PostPictureLayout): Boolean =
        side == Side.Left && next.side == Side.Right && size.share + next.size.share <= 1

    /** Where the picture goes in a column [column] wide; below [collapseBelow] it takes all of it. */
    public fun fit(column: Double, collapseBelow: Double = COLLAPSE_BELOW): PostPictureFit {
        val width = if (column.isFinite() && column > 0) column else 0.0
        if (width < collapseBelow || size == Size.Full) return PostPictureFit(width, Side.Center, wraps = false)
        return PostPictureFit(width * size.share, side, wraps = side != Side.Center)
    }

    public companion object {
        /** The column width, in dp, below which a picture takes all of it: 34rem. */
        public const val COLLAPSE_BELOW: Double = 544.0

        /** The room between two pictures that fill a row, in dp. */
        public const val ROW_GAP: Double = 20.0

        /** The whole width of the column with nothing beside it, as `bd-img-full` asks. */
        public val Whole: PostPictureLayout = PostPictureLayout(Size.Full, Side.Center)

        private const val PREFIX = "bd-img-"
        private val SPACE = Regex("\\s+")

        /**
         * The layout saved on a picture. Null when it has no width class, which
         * is every picture from before the editor had the choice: those show as
         * they always have.
         */
        public fun fromClasses(classes: String?): PostPictureLayout? {
            val names = classes.orEmpty().split(SPACE).filter { it.isNotEmpty() }.toSet()
            val size = Size.entries.firstOrNull { PREFIX + it.css in names } ?: return null
            if (size == Size.Full) return Whole
            val side = Side.entries.firstOrNull { PREFIX + it.name.lowercase() in names } ?: Side.Center
            return PostPictureLayout(size, side)
        }
    }
}

/** Where a picture goes in a column: its [width], its [side] (centered on a line of its own), and whether text [wraps] beside it. */
public data class PostPictureFit(val width: Double, val side: PostPictureLayout.Side, val wraps: Boolean)

/** One row of a post: a block on its own, or a picture with what sits beside it. */
public sealed interface PostRow {
    public data class One(val block: PostBlock) : PostRow

    /**
     * A picture the writer gave a width and side. [beside] wraps around it
     * when the column has room, and goes under it when it hasn't.
     */
    public data class Picture(
        val image: PostBlock.Image,
        val layout: PostPictureLayout,
        /** Its own caption, drawn under it. */
        val caption: PostBlock.Caption?,
        val beside: List<PostBlock>,
    ) : PostRow

    /**
     * Two pictures side by side when the column has room, one under the other
     * when it hasn't. Nothing sits beside them.
     */
    public data class Pair(val left: Picture, val right: Picture) : PostRow
}

/**
 * Which of a post's blocks sit beside a picture. Text, smaller headings and
 * lists do; a section heading, a quote, a table, code, a line, a form or
 * another picture starts below it, as in the Windows app. A picture on the
 * left and one on the right directly after it share a row when they fit. A picture with no
 * layout of its own is a row like any other block.
 */
public object PostLayout {
    public fun rows(blocks: List<PostBlock>): List<PostRow> {
        val rows = mutableListOf<PostRow>()
        var at = 0
        while (at < blocks.size) {
            val block = blocks[at]
            val layout = (block as? PostBlock.Image)?.layout
            if (block !is PostBlock.Image || layout == null) {
                rows += PostRow.One(block)
                at++
                continue
            }
            val caption = blocks.getOrNull(at + 1) as? PostBlock.Caption
            if (caption != null) at++
            val next = blocks.getOrNull(at + 1) as? PostBlock.Image
            val nextLayout = next?.layout
            if (caption == null && nextLayout != null && layout.sharesRow(nextLayout)) {
                val nextCaption = blocks.getOrNull(at + 2) as? PostBlock.Caption
                rows += PostRow.Pair(
                    PostRow.Picture(block, layout, null, emptyList()),
                    PostRow.Picture(next, nextLayout, nextCaption, emptyList()),
                )
                at += if (nextCaption == null) 2 else 3
                continue
            }
            val beside = mutableListOf<PostBlock>()
            while (layout.canWrap && at + 1 < blocks.size && sitsBeside(blocks[at + 1])) beside += blocks[++at]
            rows += PostRow.Picture(block, layout, caption, beside)
            at++
        }
        return rows
    }

    /** Whether a block may sit beside the picture above it. */
    public fun sitsBeside(block: PostBlock): Boolean = when (block) {
        is PostBlock.Paragraph, is PostBlock.ItemList, is PostBlock.Caption -> true
        is PostBlock.Heading -> block.level > 2
        else -> false
    }
}
