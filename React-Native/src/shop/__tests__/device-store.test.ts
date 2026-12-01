// [bd-file:devicestore]
import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { DatabaseSync } from 'node:sqlite'
import { beforeEach, test } from 'node:test'

import { DeviceStore, isUnreachable, outcomeOf, type SqlDatabase, type SqlValue } from '../../devicestore/store'

/**
 * The device store keeps each customer's copy apart, queues what they add,
 * and sends it in order, stopping when BusinessDash can't be reached. It runs
 * here on Node's SQLite; on the device, on expo-sqlite.
 */

function memoryDatabase(): SqlDatabase {
  const db = new DatabaseSync(':memory:')
  return {
    execAsync: async (source) => db.exec(source),
    runAsync: async (source, ...params: SqlValue[]) => db.prepare(source).run(...params),
    getAllAsync: async <T>(source: string, ...params: SqlValue[]) => db.prepare(source).all(...params) as T[],
    getFirstAsync: async <T>(source: string, ...params: SqlValue[]) =>
      (db.prepare(source).get(...params) as T | undefined) ?? null,
    withTransactionAsync: async (task) => {
      db.exec('BEGIN')
      try {
        await task()
        db.exec('COMMIT')
      } catch (error) {
        db.exec('ROLLBACK')
        throw error
      }
    },
  }
}

let store: DeviceStore
beforeEach(() => {
  store = new DeviceStore(memoryDatabase(), randomUUID)
})

const records = (...titles: string[]) => titles.map((title, i) => ({ id: `r${i}`, fields: { title } }))
const titles = async (owner: string) =>
  (await store.records<{ fields: { title: string } }>('todos', owner)).map((r) => r.fields.title)

test("keeps each customer's copy apart and in order", async () => {
  await store.replaceRecords(records('Milk', 'Eggs'), 'todos', 'ana')
  await store.replaceRecords(records('Bread'), 'todos', 'ben')
  assert.deepEqual(await titles('ana'), ['Milk', 'Eggs'])
  assert.deepEqual(await titles('ben'), ['Bread'])

  // A fresh read replaces the copy rather than adding to it.
  await store.replaceRecords(records('Eggs'), 'todos', 'ana')
  assert.deepEqual(await titles('ana'), ['Eggs'])
})

test('sends queued submissions oldest first with their keys', async () => {
  const first = await store.enqueue('todo-form', { title: 'Milk' }, 'ana')
  const second = await store.enqueue('todo-form', { title: 'Eggs' }, 'ana')
  await store.enqueue('todo-form', { title: 'Not mine' }, 'ben')

  const sent: Array<[string | undefined, string]> = []
  const result = await store.send('ana', async (_form, data, key) => {
    sent.push([data.title, key])
    return { ok: true }
  })

  assert.deepEqual(result, { sent: 2, refused: 0, waiting: false })
  assert.deepEqual(sent, [
    ['Milk', first.id],
    ['Eggs', second.id],
  ])
  assert.deepEqual(await store.queued('ana'), [])
  assert.equal((await store.queued('ben')).length, 1)
})

test('stops when offline and keeps the rest', async () => {
  await store.enqueue('todo-form', { title: 'Milk' }, 'ana')
  await store.enqueue('todo-form', { title: 'Eggs' }, 'ana')

  let tries = 0
  const result = await store.send('ana', async () => {
    tries++
    return outcomeOf({ ok: false, status: 0, reason: 'network_error', message: 'offline' })
  })

  assert.equal(tries, 1)
  assert.equal(result.waiting, true)
  assert.deepEqual(
    (await store.queued('ana')).map((item) => item.data.title),
    ['Milk', 'Eggs'],
  )
})

test('keeps a refusal with its reason until retried', async () => {
  const item = await store.enqueue('todo-form', { title: '' }, 'ana')
  const result = await store.send('ana', async () =>
    outcomeOf({ ok: false, status: 422, reason: 'validation_failed', message: 'Title is required.' }),
  )
  assert.equal(result.refused, 1)
  assert.equal((await store.queued('ana'))[0]?.refusal, 'Title is required.')
  assert.equal(await store.unsentCount('ana'), 0)

  // A refused one isn't sent again on its own...
  let tries = 0
  const count = async () => {
    tries++
    return { ok: true } as const
  }
  await store.send('ana', count)
  assert.equal(tries, 0)

  // ...only after retry.
  await store.retry(item.id)
  await store.send('ana', count)
  assert.equal(tries, 1)
  assert.deepEqual(await store.queued('ana'), [])
})

test('forgets everything of one customer', async () => {
  await store.replaceRecords(records('Milk'), 'todos', 'ana')
  await store.enqueue('todo-form', { title: 'Eggs' }, 'ana')
  await store.enqueue('todo-form', { title: 'Bread' }, 'ben')

  await store.forget('ana')

  assert.deepEqual(await titles('ana'), [])
  assert.deepEqual(await store.queued('ana'), [])
  assert.equal((await store.queued('ben')).length, 1)
})

test('reads an unreachable server as offline', () => {
  assert.equal(isUnreachable(new TypeError('Network request failed')), true)
  assert.equal(isUnreachable(Object.assign(new Error('x'), { status: 500 })), false)
  assert.equal(outcomeOf({ ok: false, status: 503, reason: 'server_error', message: 'x' }).ok, false)
})
