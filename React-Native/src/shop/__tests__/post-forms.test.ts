import assert from 'node:assert/strict'
import { test } from 'node:test'

import { plainText, postBlocks } from '../post-blocks'

test('a form in a post is a block of its own; in a quote it stays a link', () => {
  const blocks = postBlocks(
    '<p>Before</p><div class="bd-form-embed bd-form-id--1 bd-form--bake%20sale"><a href="https://acme.example/f/bake%20sale">Bake &amp; sale</a></div><blockquote><div class="bd-form-embed bd-form--x"><a href="https://acme.example/f/x">X</a></div></blockquote><div class="bd-form-embed bd-form-id--2">Not ready</div>',
  )
  assert.equal(blocks.length, 4)
  assert.deepEqual(blocks[1], {
    kind: 'form',
    slug: 'bake sale',
    name: 'Bake & sale',
    url: 'https://acme.example/f/bake%20sale',
  })
  assert.equal(blocks[2]?.kind, 'quote')
  const last = blocks[3]
  assert.equal(last?.kind === 'paragraph' && plainText(last.text), 'Not ready')
})
