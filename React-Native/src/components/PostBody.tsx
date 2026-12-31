import type { BdWrappedTextRun } from '@businessdash/sdk/react-native'
import { useEffect, useMemo, useState } from 'react'
import { Image, Linking, Platform, ScrollView, type StyleProp, StyleSheet, Text, type TextStyle, View } from 'react-native'

import { BdWrappedImage } from '@/bd/wrapped-image'
import { type PostBlock, type Run } from '@/shop/post-blocks'
import { COLLAPSE_BELOW, fitPostPicture, type PostPictureRow, postRows, ROW_GAP, SHARES } from '@/shop/post-pictures'
import { PostForm } from './PostForm'
import { shop } from './shop'

const MONO = Platform.select({ ios: 'Menlo', android: 'monospace', default: 'monospace' })

/**
 * A post's body drawn natively from `postBlocks(html)`: headings,
 * paragraphs, quotes, lists, code, photos with captions, tables and rules.
 * A picture sits at the width and side the writer picked (`BdWrappedImage`),
 * with the text beside it when there's room, as on a tablet, and under it
 * when there isn't, as on a phone. A form in the post is filled in right
 * there (`PostForm`). Nothing in a post runs in the app, and links open in
 * the browser, mail or phone app.
 */
export function PostBody({ blocks, slug }: { blocks: PostBlock[]; slug: string }) {
  const rows = useMemo(() => postRows(blocks), [blocks])
  const [width, setWidth] = useState(0)
  return (
    <View style={{ gap: 14 }} onLayout={(event) => setWidth(event.nativeEvent.layout.width)}>
      {rows.map((row, index) =>
        // Rows have no ids; a post's rows never reorder, so the index is the key.
        row.kind === 'block' ? (
          <Block key={index} block={row.block} post={slug} />
        ) : row.kind === 'pair' ? (
          <Pair key={index} left={row.left} right={row.right} column={width} post={slug} />
        ) : (
          <Picture key={index} row={row} column={width} post={slug} />
        ),
      )}
    </View>
  )
}

/**
 * A picture the writer gave a width and side. The text beside it wraps
 * around it when the column has room; when it hasn't, the picture takes the
 * whole width and the text follows as usual.
 */
function Picture({
  row,
  column,
  post,
  fills = false,
}: {
  row: PostPictureRow
  column: number
  post: string
  /** All of the width it is given, in a row with another. */
  fills?: boolean
}) {
  const ratio = usePictureRatio(row.image.url)
  const fit = fitPostPicture(row.layout, column)
  return (
    <>
      <BdWrappedImage
        src={row.image.url}
        alt={row.image.alt}
        aspectRatio={ratio}
        text={fit.wraps ? besideRuns(row.beside) : ''}
        size={fills ? 'full' : row.layout.size}
        side={row.layout.side}
        textStyle={styles.body}
        radius={10}
        caption={row.caption ? wrappedRuns(row.caption) : undefined}
        captionStyle={styles.captionRun}
      />
      {fit.wraps ? null : row.beside.map((block, index) => <Block key={index} block={block} post={post} />)}
    </>
  )
}

/** Two pictures in one row at their shares of the column, or one under the other when it's narrow. */
function Pair({ left, right, column, post }: { left: PostPictureRow; right: PostPictureRow; column: number; post: string }) {
  if (column < COLLAPSE_BELOW) {
    return (
      <>
        <Picture row={left} column={column} post={post} />
        <Picture row={right} column={column} post={post} />
      </>
    )
  }
  return (
    <View style={{ flexDirection: 'row', justifyContent: 'space-between' }}>
      {[left, right].map((row) => {
        const width = column * SHARES[row.layout.size] - ROW_GAP / 2
        return (
          <View key={row.layout.side} style={{ width }}>
            <Picture row={row} column={width} post={post} fills />
          </View>
        )
      })}
    </View>
  )
}

type WrappedRun = BdWrappedTextRun<StyleProp<TextStyle>>

/** A block's runs for `BdWrappedImage`, each in its own look; a link opens on a tap. */
function wrappedRuns(runs: Run[], look?: StyleProp<TextStyle>): WrappedRun[] {
  return runs.map((run) => {
    const link = run.link
    return {
      text: run.text,
      style: [look, runStyle(run)],
      onPress: link ? () => void Linking.openURL(link) : undefined,
      accessibilityRole: link ? 'link' : undefined,
    }
  })
}

/**
 * The blocks beside a picture as one text, for `BdWrappedImage` to wrap:
 * paragraphs, smaller headings and list items, each keeping its look and links.
 */
function besideRuns(blocks: PostBlock[]): WrappedRun[] {
  const out: WrappedRun[] = []
  const styled = (runs: Run[], look?: StyleProp<TextStyle>) => {
    out.push(...wrappedRuns(runs, look))
  }
  blocks.forEach((block, index) => {
    if (index > 0) out.push({ text: '\n\n' })
    switch (block.kind) {
      case 'heading':
        styled(block.text, [styles.headingRun, headingSize(block.level)])
        break
      case 'list':
        block.items.forEach((item, at) => {
          if (at > 0) out.push({ text: '\n' })
          const indent = '    '.repeat(item.depth)
          out.push({ text: item.marker ? `${indent}${item.marker} ` : `${indent}   `, style: styles.markerRun })
          styled(item.text)
        })
        break
      case 'caption':
        styled(block.text, styles.captionRun)
        break
      case 'paragraph':
        styled(block.text)
        break
      default:
        break
    }
  })
  return out
}

function Block({ block, post }: { block: PostBlock; post: string }) {
  switch (block.kind) {
    case 'form':
      return <PostForm form={block} post={post} />
    case 'heading':
      return (
        <Text accessibilityRole="header" style={[styles.heading, headingSize(block.level)]}>
          <Runs runs={block.text} />
        </Text>
      )
    case 'paragraph':
      return (
        <Text style={styles.body}>
          <Runs runs={block.text} />
        </Text>
      )
    case 'quote':
      return (
        <View style={styles.quote}>
          <Text style={[styles.body, { fontStyle: 'italic' }]}>
            <Runs runs={block.text} />
          </Text>
        </View>
      )
    case 'list':
      return (
        <View style={{ gap: 6 }}>
          {block.items.map((item, index) => (
            <View key={index} style={[styles.listItem, { paddingLeft: item.depth * 18 }]}>
              <Text style={[styles.body, styles.marker]}>{item.marker}</Text>
              <Text style={[styles.body, { flex: 1, minWidth: 0 }]}>
                <Runs runs={item.text} />
              </Text>
            </View>
          ))}
        </View>
      )
    case 'code':
      return (
        <ScrollView horizontal style={styles.code} contentContainerStyle={{ padding: 12 }}>
          <Text style={styles.codeText}>{block.text}</Text>
        </ScrollView>
      )
    case 'image':
      return <PostImage url={block.url} alt={block.alt} />
    case 'caption':
      return (
        <Text style={styles.caption}>
          <Runs runs={block.text} />
        </Text>
      )
    case 'table':
      return (
        <ScrollView horizontal>
          <View style={styles.table}>
            {block.rows.map((row, r) => (
              <View key={r} style={[styles.tableRow, row.isHeader && { backgroundColor: shop.soft }]}>
                {row.cells.map((cell, c) => (
                  <Text key={c} style={[styles.cell, row.isHeader && { fontWeight: '700' }]}>
                    <Runs runs={cell} />
                  </Text>
                ))}
              </View>
            ))}
          </View>
        </ScrollView>
      )
    case 'rule':
      return <View style={styles.rule} />
  }
}

/** A run's own look: bold, italic, struck through, code or a link. */
function runStyle(run: Run): StyleProp<TextStyle> {
  return [
    run.bold && { fontWeight: '700' },
    run.italic && { fontStyle: 'italic' },
    run.strike && { textDecorationLine: 'line-through' },
    run.code && { fontFamily: MONO, backgroundColor: shop.soft },
    run.link ? styles.link : null,
  ]
}

/** Styled stretches inside one `Text`, so they wrap as one paragraph. */
function Runs({ runs }: { runs: Run[] }) {
  return (
    <>
      {runs.map((run, index) => {
        const link = run.link
        return (
          <Text
            key={index}
            style={runStyle(run)}
            accessibilityRole={link ? 'link' : undefined}
            onPress={link ? () => void Linking.openURL(link) : undefined}
          >
            {run.text}
          </Text>
        )
      })}
    </>
  )
}

/** A picture's width over its height, once it's known. */
function usePictureRatio(url: string): number {
  const [ratio, setRatio] = useState(16 / 9)
  useEffect(() => {
    Image.getSize(
      url,
      (width, height) => {
        if (width > 0 && height > 0) setRatio(width / height)
      },
      () => {},
    )
  }, [url])
  return ratio
}

/** A photo at its own shape once its size is known. */
function PostImage({ url, alt }: { url: string; alt: string }) {
  const ratio = usePictureRatio(url)
  return (
    <Image
      source={{ uri: url }}
      style={{ width: '100%', aspectRatio: ratio, borderRadius: 10, backgroundColor: shop.soft }}
      resizeMode="contain"
      accessibilityLabel={alt || undefined}
      accessible={!!alt}
    />
  )
}

function headingSize(level: number) {
  return { fontSize: level <= 1 ? 26 : level === 2 ? 22 : level === 3 ? 19 : 17 }
}

const styles = StyleSheet.create({
  heading: { fontWeight: '800', color: shop.text, marginTop: 6 },
  body: { fontSize: 16, lineHeight: 24, color: shop.text },
  quote: { borderLeftWidth: 3, borderLeftColor: shop.accent, paddingLeft: 12 },
  listItem: { flexDirection: 'row', gap: 8 },
  marker: { minWidth: 18, color: shop.muted },
  code: { backgroundColor: shop.soft, borderRadius: 10 },
  codeText: { fontFamily: MONO, fontSize: 13, color: shop.text },
  caption: { fontSize: 13, color: shop.muted, textAlign: 'center' },
  table: { borderWidth: 1, borderColor: shop.border, borderRadius: 8, overflow: 'hidden' },
  tableRow: { flexDirection: 'row', borderBottomWidth: 1, borderBottomColor: shop.border },
  cell: { width: 140, padding: 8, color: shop.text },
  rule: { height: 1, backgroundColor: shop.border, marginVertical: 6 },
  link: { color: shop.accent, textDecorationLine: 'underline' },
  // Beside a picture: one text, so a heading and a caption are runs in it.
  headingRun: { fontWeight: '800' },
  captionRun: { fontSize: 13, color: shop.muted },
  markerRun: { color: shop.muted },
})
