// [bd-file:devicestore]
/**
 * The device store: the sync manager this app was made with.
 *
 * It keeps, in SQLite on this device:
 *
 * - a copy of the custom-table records each signed-in customer last read, so
 *   a screen can show them when BusinessDash can't be reached, and
 * - the form submissions they made, until BusinessDash has them, so nothing
 *   they add is lost to a dropped connection.
 *
 * Nothing here leaves the device except through BusinessDash's API, under the
 * customer's own session, so row-level security still decides what each
 * customer gets. Everything is kept per customer (`owner`: their user id) and
 * forgotten when they sign out.
 *
 * What it doesn't do: live updates (a change made elsewhere shows on the next
 * read), or edits and deletes while offline (the starter only adds). See the
 * Sync Managers page in the docs for when a full sync engine is worth it.
 *
 * This file has no Expo imports, so its tests run in Node against Node's own
 * SQLite. `./index.ts` opens it on the device with expo-sqlite.
 */

export type SqlValue = string | number | null

/** The part of expo-sqlite's `SQLiteDatabase` the store uses. */
export interface SqlDatabase {
  execAsync(source: string): Promise<void>
  runAsync(source: string, ...params: SqlValue[]): Promise<unknown>
  getAllAsync<T>(source: string, ...params: SqlValue[]): Promise<T[]>
  getFirstAsync<T>(source: string, ...params: SqlValue[]): Promise<T | null>
  withTransactionAsync(task: () => Promise<void>): Promise<void>
}

/** A submission waiting on this device. `id` is also its Idempotency-Key. */
export type QueuedItem = {
  id: string
  form: string
  data: Record<string, string>
  queuedAt: number
  /** Why BusinessDash refused it; null while it's waiting to be sent. */
  refusal: string | null
}

/** What one `send` did. `waiting`: some are still waiting, as BusinessDash couldn't be reached. */
export type SendResult = { sent: number; refused: number; waiting: boolean }

/** What submitting one queued item came to. */
export type SubmitOutcome = { ok: true } | { ok: false; retryLater: boolean; message: string }

const SCHEMA = `
  CREATE TABLE IF NOT EXISTS stored_records (
    owner TEXT NOT NULL,
    object TEXT NOT NULL,
    record_id TEXT NOT NULL,
    position INTEGER NOT NULL,
    json TEXT NOT NULL,
    PRIMARY KEY (owner, object, record_id)
  );
  CREATE TABLE IF NOT EXISTS queued_submissions (
    id TEXT NOT NULL PRIMARY KEY,
    owner TEXT NOT NULL,
    form TEXT NOT NULL,
    data TEXT NOT NULL,
    queued_at INTEGER NOT NULL,
    attempts INTEGER NOT NULL DEFAULT 0,
    refusal TEXT
  );
  CREATE INDEX IF NOT EXISTS queued_submissions_owner ON queued_submissions (owner);
`

type QueuedRow = { id: string; form: string; data: string; queued_at: number; refusal: string | null }

export class DeviceStore {
  private readonly ready: Promise<void>
  private sending = false

  constructor(
    private readonly db: SqlDatabase,
    /** Makes a queue id (a UUID): it's sent as the Idempotency-Key. */
    private readonly newId: () => string,
  ) {
    this.ready = db.execAsync(SCHEMA)
  }

  // ── Records ─────────────────────────────────────────────────────────

  /** The copy of `object`'s records saved for `owner`, in the order BusinessDash listed them. */
  async records<T>(object: string, owner: string): Promise<T[]> {
    await this.ready
    const rows = await this.db.getAllAsync<{ json: string }>(
      'SELECT json FROM stored_records WHERE owner = ? AND object = ? ORDER BY position',
      owner,
      object,
    )
    return rows.flatMap((row) => {
      try {
        return [JSON.parse(row.json) as T]
      } catch {
        return []
      }
    })
  }

  /** Replaces `owner`'s copy of `object` with what BusinessDash just sent. */
  async replaceRecords(records: ReadonlyArray<{ id: string }>, object: string, owner: string): Promise<void> {
    await this.ready
    await this.db.withTransactionAsync(async () => {
      await this.db.runAsync('DELETE FROM stored_records WHERE owner = ? AND object = ?', owner, object)
      for (const [position, record] of records.entries()) {
        await this.db.runAsync(
          'INSERT OR REPLACE INTO stored_records (owner, object, record_id, position, json) VALUES (?, ?, ?, ?, ?)',
          owner,
          object,
          record.id,
          position,
          JSON.stringify(record),
        )
      }
    })
  }

  // ── Queued submissions ──────────────────────────────────────────────

  /** `owner`'s submissions BusinessDash doesn't have yet, oldest first; `form` narrows them to one form. */
  async queued(owner: string, form?: string): Promise<QueuedItem[]> {
    await this.ready
    const rows = await this.db.getAllAsync<QueuedRow>(
      'SELECT id, form, data, queued_at, refusal FROM queued_submissions WHERE owner = ? ORDER BY queued_at, rowid',
      owner,
    )
    return rows.filter((row) => form === undefined || row.form === form).map(toItem)
  }

  /** How many of `owner`'s submissions are waiting to be sent (not counting refused ones). */
  async unsentCount(owner: string): Promise<number> {
    await this.ready
    const row = await this.db.getFirstAsync<{ n: number }>(
      'SELECT COUNT(*) AS n FROM queued_submissions WHERE owner = ? AND refusal IS NULL',
      owner,
    )
    return row?.n ?? 0
  }

  /** Saves a submission on the device. Send it with `send`. */
  async enqueue(form: string, data: Record<string, string>, owner: string): Promise<QueuedItem> {
    await this.ready
    const item: QueuedItem = { id: this.newId(), form, data, queuedAt: Date.now(), refusal: null }
    await this.db.runAsync(
      'INSERT INTO queued_submissions (id, owner, form, data, queued_at) VALUES (?, ?, ?, ?, ?)',
      item.id,
      owner,
      form,
      JSON.stringify(data),
      item.queuedAt,
    )
    return item
  }

  /** Takes a submission off the queue without sending it. */
  async remove(id: string): Promise<void> {
    await this.ready
    await this.db.runAsync('DELETE FROM queued_submissions WHERE id = ?', id)
  }

  /** Puts a refused submission back in line to be sent again. */
  async retry(id: string): Promise<void> {
    await this.ready
    await this.db.runAsync('UPDATE queued_submissions SET refusal = NULL WHERE id = ?', id)
  }

  /**
   * Sends `owner`'s queued submissions, oldest first, each with its queue id
   * as the Idempotency-Key so a resend after a lost reply can't store it
   * twice. Stops at the first one that couldn't reach BusinessDash; the rest
   * wait for the next try. One BusinessDash refused (it broke the form's
   * rules) is kept with the reason and not sent again until `retry`.
   */
  async send(
    owner: string,
    submit: (form: string, data: Record<string, string>, idempotencyKey: string) => Promise<SubmitOutcome>,
  ): Promise<SendResult> {
    const result: SendResult = { sent: 0, refused: 0, waiting: false }
    if (this.sending) return result
    this.sending = true
    try {
      for (const item of await this.queued(owner)) {
        if (item.refusal !== null) continue
        await this.db.runAsync('UPDATE queued_submissions SET attempts = attempts + 1 WHERE id = ?', item.id)
        let outcome: SubmitOutcome
        try {
          outcome = await submit(item.form, item.data, item.id)
        } catch (error) {
          // Thrown, not answered: it never got a reply from BusinessDash.
          outcome = { ok: false, retryLater: true, message: String(error) }
        }
        if (outcome.ok) {
          await this.remove(item.id)
          result.sent++
        } else if (outcome.retryLater) {
          result.waiting = true
          return result
        } else {
          await this.db.runAsync('UPDATE queued_submissions SET refusal = ? WHERE id = ?', outcome.message, item.id)
          result.refused++
        }
      }
      return result
    } finally {
      this.sending = false
    }
  }

  // ── Signing out ─────────────────────────────────────────────────────

  /** Forgets everything kept for `owner`: their saved records and anything they queued that BusinessDash doesn't have yet. */
  async forget(owner: string): Promise<void> {
    await this.ready
    await this.db.withTransactionAsync(async () => {
      await this.db.runAsync('DELETE FROM stored_records WHERE owner = ?', owner)
      await this.db.runAsync('DELETE FROM queued_submissions WHERE owner = ?', owner)
    })
  }
}

/**
 * Reads `forms.submit`'s answer (it resolves, never throws): worth sending
 * again later when BusinessDash couldn't be reached, was busy, or the plan
 * needs attention; anything else is a refusal.
 */
export function outcomeOf(
  result: { ok: true } | { ok: false; status: number; reason: string; message: string },
): SubmitOutcome {
  if (result.ok) return { ok: true }
  const retryLater =
    RETRY_LATER.has(result.reason) || result.status === 408 || result.status === 429 || result.status >= 500
  return { ok: false, retryLater, message: result.message }
}

const RETRY_LATER = new Set([
  'network_error',
  'rate_limited',
  'server_error',
  'plan_required',
  'payment_required',
  'service_suspended',
])

/** The request never reached BusinessDash (no network, airplane mode, a timeout): read the saved copy instead. */
export function isUnreachable(error: unknown): boolean {
  if (error instanceof TypeError) return true // fetch's "Network request failed"
  const name = (error as { name?: unknown } | null)?.name
  return name === 'AbortError' || name === 'TimeoutError'
}

function toItem(row: QueuedRow): QueuedItem {
  let data: Record<string, string> = {}
  try {
    const parsed: unknown = JSON.parse(row.data)
    if (parsed && typeof parsed === 'object') {
      data = Object.fromEntries(Object.entries(parsed).map(([key, value]) => [key, String(value)]))
    }
  } catch {
    // Unreadable: send it as empty rather than lose the row.
  }
  return { id: row.id, form: row.form, data, queuedAt: row.queued_at, refusal: row.refusal }
}
