import type { PostBlock, Run } from './post-blocks'

/**
 * A post's pictures at the width and side the writer picked. The post editor
 * saves them as classes on the picture (`bd-img-half bd-img-right`); the web
 * lays them out with CSS, and the app with `BdWrappedImage`: its share
 * of the column with the text beside it, or the whole width with the text
 * under it once the column is narrower than 544 points, as on a phone.
 *
 * The SDK's `wrappedImageFromClasses` and `fitWrappedImage` are the rules;
 * `wrapped-image-parity.json` holds their answers and the tests replay them.
 * The Swift, Kotlin, Flutter and Windows starters read pictures the same way.
 */

export type PostPictureSize = 'quarter' | 'third' | 'half' | 'two-thirds' | 'three-quarters' | 'full'
export type PostPictureSide = 'left' | 'right' | 'center'

export type PostPictureLayout = { size: PostPictureSize; side: PostPictureSide }

/** Where a picture goes in a column of a given width. */
export type PostPictureFit = {
  width: number
  /** Centered when it's on a line of its own. */
  side: PostPictureSide
  /** Text goes beside it, then on under it. */
  wraps: boolean
}

/** The column width, in points, below which a picture takes all of it. */
export const COLLAPSE_BELOW = 544

/** The room between two pictures that fill a row, in points. */
export const ROW_GAP = 20

const SIZES: PostPictureSize[] = ['quarter', 'third', 'half', 'two-thirds', 'three-quarters', 'full']
/** Each width's part of the column. */
export const SHARES: Record<PostPictureSize, number> = {
  quarter: 1 / 4,
  third: 1 / 3,
  half: 1 / 2,
  'two-thirds': 2 / 3,
  'three-quarters': 3 / 4,
  full: 1,
}
const SIDES: PostPictureSide[] = ['left', 'right', 'center']

/**
 * The layout the post editor saved on a picture. Null when it has no width
 * class, which is every picture from before the editor had the choice: those
 * show as they always have.
 */
export function postPictureLayout(classes: string | null | undefined): PostPictureLayout | null {
  const names = (classes ?? '').split(/\s+/).filter(Boolean)
  const size = SIZES.find((each) => names.includes(`bd-img-${each}`))
  if (!size) return null
  if (size === 'full') return { size, side: 'center' }
  return { size, side: SIDES.find((each) => names.includes(`bd-img-${each}`)) ?? 'center' }
}

/** Whether text can go beside the picture when there's room. */
export function canWrap(layout: PostPictureLayout): boolean {
  return layout.size !== 'full' && layout.side !== 'center'
}

/**
 * Whether two pictures, one right after the other, share a row: the first on
 * the left and the second on the right, in widths that fit together. Any room
 * left over stays blank between them.
 */
export function sharesRow(first: PostPictureLayout, next: PostPictureLayout): boolean {
  return first.side === 'left' && next.side === 'right' && SHARES[first.size] + SHARES[next.size] <= 1
}

/** Where the picture goes in a column this wide. */
export function fitPostPicture(
  layout: PostPictureLayout,
  column: number,
  collapseBelow = COLLAPSE_BELOW,
): PostPictureFit {
  const width = Number.isFinite(column) && column > 0 ? column : 0
  if (width < collapseBelow || layout.size === 'full') return { width, side: 'center', wraps: false }
  return {
    width: width * SHARES[layout.size],
    side: layout.side,
    wraps: layout.side !== 'center',
  }
}

type PostImage = Extract<PostBlock, { kind: 'image' }>

/** One row of a post: a block on its own, or a picture with what sits beside it. */
export type PostRow =
  | { kind: 'block'; block: PostBlock }
  | PostPictureRow
  /**
   * Two pictures side by side when the column has room, one under the other
   * when it hasn't. Nothing sits beside them.
   */
  | { kind: 'pair'; left: PostPictureRow; right: PostPictureRow }

export type PostPictureRow = {
  kind: 'picture'
  image: PostImage
  layout: PostPictureLayout
  /** Its own caption, drawn under it. */
  caption: Run[] | null
  /** Wraps around it when the column has room, and goes under it when it hasn't. */
  beside: PostBlock[]
}

/**
 * A post's blocks as rows. Text, smaller headings and lists sit beside a
 * picture, and a section heading, a quote, a table, code, a line, a form or
 * another picture starts below it, as in the Windows app. A picture on the
 * left and one on the right directly after it share a row when they fit. A picture with no
 * layout of its own is a row like any other block.
 */
export function postRows(blocks: PostBlock[]): PostRow[] {
  const rows: PostRow[] = []
  for (let at = 0; at < blocks.length; at++) {
    const block = blocks[at]
    const layout = block.kind === 'image' ? block.layout : undefined
    if (block.kind !== 'image' || !layout) {
      rows.push({ kind: 'block', block })
      continue
    }
    const next = blocks[at + 1]
    const caption = next?.kind === 'caption' ? next.text : null
    if (caption) at++
    if (next?.kind === 'image' && next.layout && sharesRow(layout, next.layout)) {
      const after = blocks[at + 2]
      const nextCaption = after?.kind === 'caption' ? after.text : null
      rows.push({
        kind: 'pair',
        left: { kind: 'picture', image: block, layout, caption: null, beside: [] },
        right: { kind: 'picture', image: next, layout: next.layout, caption: nextCaption, beside: [] },
      })
      at += nextCaption ? 2 : 1
      continue
    }
    const beside: PostBlock[] = []
    while (canWrap(layout) && at + 1 < blocks.length && sitsBeside(blocks[at + 1])) {
      beside.push(blocks[at + 1])
      at++
    }
    rows.push({ kind: 'picture', image: block, layout, caption, beside })
  }
  return rows
}

/** Whether a block may sit beside the picture above it. */
export function sitsBeside(block: PostBlock): boolean {
  switch (block.kind) {
    case 'paragraph':
    case 'list':
    case 'caption':
      return true
    case 'heading':
      return block.level > 2
    default:
      return false
  }
}
