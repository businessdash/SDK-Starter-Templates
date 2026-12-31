import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { describe, it } from 'node:test'

import { postBlocks } from '../post-blocks'
import {
  COLLAPSE_BELOW,
  fitPostPicture,
  type PostPictureFit,
  type PostPictureLayout,
  postPictureLayout,
  postRows,
  sharesRow,
} from '../post-pictures'

type Answers = {
  collapseBelow: number
  classes: { classes: string | null; layout: PostPictureLayout | null }[]
  fits: (PostPictureLayout & { column: number; collapseBelow: number; fit: PostPictureFit })[]
  pairs: { first: string; second: string; shareRow: boolean }[]
}

/** The SDK's answers, written by `gen-native-forms.ts`: the Swift, Kotlin, Flutter and Windows apps replay them too. */
const answers = JSON.parse(
  readFileSync(new URL('./wrapped-image-parity.json', import.meta.url), 'utf8'),
) as Answers

describe("a post's pictures", () => {
  it('read their width and side as the SDK does', () => {
    assert.equal(answers.collapseBelow, COLLAPSE_BELOW)
    assert.ok(answers.classes.length >= 16)
    for (const { classes, layout } of answers.classes) {
      assert.deepEqual(postPictureLayout(classes), layout, `${classes}`)
    }
  })

  it('sit in a column as the SDK puts them', () => {
    assert.ok(answers.fits.length >= 12)
    for (const { size, side, column, collapseBelow, fit } of answers.fits) {
      assert.deepEqual(fitPostPicture({ size, side }, column, collapseBelow), fit, `${size} ${side} in ${column}`)
    }
  })

  it('share a row as the SDK says', () => {
    assert.ok(answers.pairs.length >= 10)
    for (const { first, second, shareRow } of answers.pairs) {
      const [a, b] = [postPictureLayout(first), postPictureLayout(second)]
      assert.ok(a && b)
      assert.equal(sharesRow(a, b), shareRow, `${first} then ${second}`)
    }
    const rows = postRows(
      postBlocks(
        '<img src="https://img.example/a.jpg" class="bd-img-quarter bd-img-left"><img src="https://img.example/b.jpg" class="bd-img-three-quarters bd-img-right"><p>After</p>',
      ),
    )
    assert.deepEqual(rows.map((row) => row.kind), ['pair', 'block'])
  })

  it('carry their layout from the post', () => {
    const blocks = postBlocks(
      '<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-third bd-img-left"><img src="https://img.example/b.jpg" class="bd-img-full"><img src="https://img.example/c.jpg">',
    )
    assert.deepEqual(blocks, [
      { kind: 'image', url: 'https://img.example/a.jpg', alt: 'Oven', layout: { size: 'third', side: 'left' } },
      { kind: 'image', url: 'https://img.example/b.jpg', alt: '', layout: { size: 'full', side: 'center' } },
      { kind: 'image', url: 'https://img.example/c.jpg', alt: '' },
    ])
  })

  it('have text, smaller headings and lists beside them', () => {
    const rows = postRows(
      postBlocks(
        '<figure><img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left"><figcaption>Our oven</figcaption></figure><p>One</p><h3>Small</h3><ul><li>A</li></ul><p>Two</p><h2>Next</h2><p>Three</p>',
      ),
    )
    assert.deepEqual(
      rows.map((row) => row.kind),
      ['picture', 'block', 'block'],
    )
    const picture = rows[0]
    assert.ok(picture?.kind === 'picture')
    assert.deepEqual(picture.layout, { size: 'half', side: 'left' })
    assert.equal(picture.caption?.map((run) => run.text).join(''), 'Our oven')
    assert.deepEqual(
      picture.beside.map((block) => block.kind),
      ['paragraph', 'heading', 'list', 'paragraph'],
    )
    assert.equal(rows[1]?.kind === 'block' && rows[1].block.kind, 'heading')
  })

  it('start a quote, code, a table, a line, a form or another picture below them', () => {
    for (const next of [
      '<blockquote>Q</blockquote>',
      '<pre>code</pre>',
      '<table><tr><td>1</td></tr></table>',
      '<hr>',
      '<div class="bd-form-embed bd-form--x"><a href="https://acme.example/f/x">X</a></div>',
      '<img src="https://img.example/b.jpg" class="bd-img-third bd-img-left">',
    ]) {
      const rows = postRows(postBlocks(`<img src="https://img.example/a.jpg" class="bd-img-half bd-img-left">${next}<p>After</p>`))
      const first = rows[0]
      assert.ok(first?.kind === 'picture', next)
      assert.deepEqual(first.beside, [], next)
      assert.ok(rows.length >= 2, next)
    }
  })

  it('on a line of their own have nothing beside them', () => {
    for (const classes of ['bd-img-full', 'bd-img-half bd-img-center', 'bd-img-third']) {
      const rows = postRows(postBlocks(`<img src="https://img.example/a.jpg" class="${classes}"><p>After</p>`))
      assert.ok(rows[0]?.kind === 'picture' && rows[0].beside.length === 0, classes)
      assert.equal(rows[1]?.kind, 'block', classes)
    }
  })

  it('from before the choice are a row like any other', () => {
    const rows = postRows(postBlocks('<img src="https://img.example/a.jpg" alt="Old"><p>After</p>'))
    assert.deepEqual(rows[0], {
      kind: 'block',
      block: { kind: 'image', url: 'https://img.example/a.jpg', alt: 'Old' },
    })
  })
})
