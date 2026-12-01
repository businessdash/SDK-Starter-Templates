import { useEffect, useState } from 'react'
import { Button, FlatList, RefreshControl, StyleSheet, Text, TextInput, View } from 'react-native'

import { getBd, getBdDev, SITE_ID } from '@/bd/client'
import { useCustomer, type Customer } from '@/bd/customer'
// [bd:devicestore]
import { getDeviceStore, isUnreachable, outcomeOf, useWhenBack } from '@/devicestore'
// [/bd:devicestore]

/**
 * The `todos` table's universalIdentifier (`TODOS_OBJECT_ID` in
 * bd.data-model.config.ts). It's made from the table's name, so it's the same
 * in every workspace.
 */
export const TODOS_OBJECT = '9c850fdb-31c5-52a7-a796-b23ffc242b1f'

/** The table's generated create form. Set it Live in the dashboard. */
export const TODO_FORM = 'todo-form'

type Todo = {
  id: string
  title: string
  done: boolean
  /** Added on this device; BusinessDash doesn't have it yet. */
  queued?: boolean
  /** Why BusinessDash refused it, when it did. */
  refusal?: string | null
}

type TodoRecord = { id: string; fields: Record<string, unknown> }

function toTodo(record: TodoRecord): Todo {
  const title = record.fields.title
  return { id: record.id, title: typeof title === 'string' && title ? title : 'Untitled', done: record.fields.done === true }
}

/**
 * The signed-in customer's own todos: the `todos` table in your custom
 * database (bd.data-model.config.ts). Row-level security gives each customer
 * only the todos they added, so every read and submission carries their
 * session. Opened from the Account tab.
 */
export default function TodosScreen() {
  const { customer } = useCustomer()
  const [todos, setTodos] = useState<Todo[] | undefined>(undefined)
  const [problem, setProblem] = useState<string | null>(null)
  const [draft, setDraft] = useState('')
  const [adding, setAdding] = useState(false)
  const [refreshing, setRefreshing] = useState(false)
  // [bd:devicestore]
  /** The list on screen is the copy saved on this device: BusinessDash couldn't be reached. */
  const [showingSavedCopy, setShowingSavedCopy] = useState(false)
  // [/bd:devicestore]

  /** Sends anything waiting, then reads the list. */
  async function refresh(who: Customer) {
    // [bd:devicestore]
    await sendQueued(who)
    // [/bd:devicestore]
    await load(who)
  }

  async function load(who: Customer) {
    const data = SITE_ID ? getBdDev()?.site(SITE_ID).dataModel.withSession(who.token) : null
    if (!data) return
    try {
      const result = await data.listAllRecords({ object: TODOS_OBJECT })
      if (!result.available) {
        setProblem("Your plan doesn't include the custom database yet.")
        return
      }
      const records: TodoRecord[] = result.records
      // [bd:devicestore]
      await getDeviceStore()?.replaceRecords(records, TODOS_OBJECT, who.userId)
      setShowingSavedCopy(false)
      // [/bd:devicestore]
      setTodos([
        ...records.map(toTodo),
        // [bd:devicestore]
        ...(await queuedTodos(who)),
        // [/bd:devicestore]
      ])
      setProblem(null)
    } catch (error) {
      // [bd:devicestore]
      const store = getDeviceStore()
      if (store && isUnreachable(error)) {
        const saved = await store.records<TodoRecord>(TODOS_OBJECT, who.userId)
        setTodos([...saved.map(toTodo), ...(await queuedTodos(who))])
        setShowingSavedCopy(true)
        return
      }
      // [/bd:devicestore]
      setProblem("Your todos couldn't be loaded. Pull to try again.")
    }
  }

  async function add() {
    const title = draft.trim()
    const bd = getBd()
    if (!title || !customer || !bd) return
    setProblem(null)
    // [bd:devicestore]
    // Saved on the device first, so a dropped connection can't lose it, then
    // sent with its queue id as the Idempotency-Key.
    const store = getDeviceStore()
    if (store) {
      await store.enqueue(TODO_FORM, { title }, customer.userId)
      setDraft('')
      await refresh(customer)
      return
    }
    // [/bd:devicestore]
    setAdding(true)
    try {
      const result = await bd.forms.submit(TODO_FORM, { title }, { sessionToken: customer.token })
      if (!result.ok) {
        setProblem(result.message)
        return
      }
      setDraft('')
      await load(customer)
    } finally {
      setAdding(false)
    }
  }
  // [bd:devicestore]

  /** What was added on this device and isn't in BusinessDash yet. */
  async function queuedTodos(who: Customer): Promise<Todo[]> {
    const queued = (await getDeviceStore()?.queued(who.userId, TODO_FORM)) ?? []
    return queued.map((item) => ({
      id: item.id,
      title: item.data.title || 'Untitled',
      done: false,
      queued: true,
      refusal: item.refusal,
    }))
  }

  /** Sends the todos added on this device that BusinessDash doesn't have yet. */
  async function sendQueued(who: Customer) {
    const bd = getBd()
    if (!bd) return
    await getDeviceStore()?.send(who.userId, async (form, data, key) =>
      outcomeOf(await bd.forms.submit(form, data, { sessionToken: who.token, idempotencyKey: key })),
    )
  }

  async function discard(todo: Todo) {
    if (!customer) return
    await getDeviceStore()?.remove(todo.id)
    await load(customer)
  }

  async function retry(todo: Todo) {
    if (!customer) return
    await getDeviceStore()?.retry(todo.id)
    await refresh(customer)
  }

  // Send what's waiting as soon as there's a network, or the app is back.
  useWhenBack(() => {
    if (customer) void refresh(customer)
  })
  // [/bd:devicestore]

  useEffect(() => {
    if (customer) void refresh(customer)
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per customer
  }, [customer])

  async function pullToRefresh() {
    if (!customer) return
    setRefreshing(true)
    await refresh(customer)
    setRefreshing(false)
  }

  if (customer === null) {
    return (
      <View style={styles.center}>
        <Text style={styles.muted}>Sign in on the Account tab to see your todos.</Text>
      </View>
    )
  }

  return (
    <FlatList
      data={todos ?? []}
      keyExtractor={(todo) => todo.id}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={pullToRefresh} />}
      ListHeaderComponent={
        <View style={styles.header}>
          {/* [bd:devicestore] */}
          {showingSavedCopy ? (
            <Text style={styles.notice}>
              You're offline. These are the todos saved on this device; new ones are sent when you're back online.
            </Text>
          ) : null}
          {/* [/bd:devicestore] */}
          <View style={styles.addRow}>
            <TextInput
              style={styles.input}
              value={draft}
              onChangeText={setDraft}
              placeholder="Add a todo"
              returnKeyType="done"
              onSubmitEditing={() => void add()}
            />
            <Button title="Add" disabled={!draft.trim() || adding} onPress={() => void add()} />
          </View>
          {problem ? <Text style={styles.error}>{problem}</Text> : null}
          <Text style={styles.muted}>Only you see your todos. Your team sees them all in the dashboard.</Text>
        </View>
      }
      ListEmptyComponent={
        todos ? <Text style={[styles.muted, styles.empty]}>Nothing yet. Add your first todo above.</Text> : undefined
      }
      renderItem={({ item: todo }) => (
        <View style={styles.row}>
          <View style={styles.rowText}>
            <Text style={todo.done ? styles.done : undefined}>{todo.title}</Text>
            {/* [bd:devicestore] */}
            {todo.refusal ? (
              <Text style={styles.error}>{todo.refusal}</Text>
            ) : todo.queued ? (
              <Text style={styles.muted}>Waiting to send</Text>
            ) : null}
            {/* [/bd:devicestore] */}
          </View>
          {/* [bd:devicestore] */}
          {todo.queued ? (
            <View style={styles.actions}>
              {todo.refusal ? <Button title="Try again" onPress={() => void retry(todo)} /> : null}
              <Button title="Remove" onPress={() => void discard(todo)} />
            </View>
          ) : null}
          {/* [/bd:devicestore] */}
        </View>
      )}
    />
  )
}

const styles = StyleSheet.create({
  center: { flex: 1, padding: 24, justifyContent: 'center' },
  header: { padding: 16, gap: 8 },
  addRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  input: { flex: 1, borderWidth: 1, borderColor: '#d1d5db', borderRadius: 8, paddingHorizontal: 12, paddingVertical: 8 },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    paddingHorizontal: 16,
    paddingVertical: 12,
    borderBottomWidth: StyleSheet.hairlineWidth,
    borderColor: '#e5e7eb',
  },
  rowText: { flex: 1, gap: 2 },
  actions: { flexDirection: 'row' },
  done: { textDecorationLine: 'line-through', color: '#6b7280' },
  notice: { padding: 12, borderRadius: 8, backgroundColor: '#fef3c7', color: '#92400e' },
  error: { color: '#b42318', fontSize: 13 },
  muted: { color: '#6b7280', fontSize: 13 },
  empty: { padding: 24, textAlign: 'center' },
})
