// [bd-file:devicestore]
package app.bdstarter

import app.bd.BdHttpException
import app.bd.BdTransportException
import app.bdstarter.devicestore.DeviceStore
import app.bdstarter.devicestore.SendResult
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import java.io.IOException

/** The device store keeps each customer's copy apart, queues what they add, and sends it in order, stopping when BusinessDash can't be reached. */
@RunWith(RobolectricTestRunner::class)
class DeviceStoreTest {
    private val store = DeviceStore.inMemory(RuntimeEnvironment.getApplication())

    private fun records(vararg titles: String) = titles.mapIndexed { i, title ->
        Json.parseToJsonElement("""{"id":"r$i","fields":{"title":"$title"}}""")
    }

    private fun titles(records: List<kotlinx.serialization.json.JsonElement>) =
        records.map { ((it as JsonObject)["fields"] as JsonObject)["title"].let { t -> (t as JsonPrimitive).content } }

    @Test
    fun `keeps each customer's copy apart and in order`() = runBlocking {
        store.replaceRecords(records("Milk", "Eggs"), "todos", "ana")
        store.replaceRecords(records("Bread"), "todos", "ben")
        assertEquals(listOf("Milk", "Eggs"), titles(store.records("todos", "ana")))
        assertEquals(listOf("Bread"), titles(store.records("todos", "ben")))

        // A fresh read replaces the copy rather than adding to it.
        store.replaceRecords(records("Eggs"), "todos", "ana")
        assertEquals(listOf("Eggs"), titles(store.records("todos", "ana")))
    }

    @Test
    fun `sends queued submissions oldest first with their keys`() = runBlocking {
        val first = store.enqueue("todo-form", mapOf("title" to "Milk"), "ana")
        val second = store.enqueue("todo-form", mapOf("title" to "Eggs"), "ana")
        store.enqueue("todo-form", mapOf("title" to "Not mine"), "ben")

        val sent = mutableListOf<Pair<String, String>>()
        val result = store.send("ana") { _, data, key -> sent += (data["title"].orEmpty() to key) }

        assertEquals(SendResult(sent = 2), result)
        assertEquals(listOf("Milk" to first.id, "Eggs" to second.id), sent)
        assertTrue(store.queued("ana").isEmpty())
        assertEquals(1, store.queued("ben").size)
    }

    @Test
    fun `stops when offline and keeps the rest`() = runBlocking {
        store.enqueue("todo-form", mapOf("title" to "Milk"), "ana")
        store.enqueue("todo-form", mapOf("title" to "Eggs"), "ana")

        var tries = 0
        val result = store.send("ana") { _, _, _ ->
            tries++
            throw BdTransportException(IOException("offline"))
        }

        assertEquals(1, tries)
        assertTrue(result.waiting)
        assertEquals(listOf("Milk", "Eggs"), store.queued("ana").map { it.data["title"] })
    }

    @Test
    fun `keeps a refusal with its reason until retried`() = runBlocking {
        val item = store.enqueue("todo-form", mapOf("title" to ""), "ana")
        val result = store.send("ana") { _, _, _ -> throw BdHttpException(422, "forms/todo-form", "Title is required.") }
        assertEquals(1, result.refused)
        assertNotNull(store.queued("ana").single().refusal)

        // A refused one isn't sent again on its own...
        var tries = 0
        store.send("ana") { _, _, _ -> tries++ }
        assertEquals(0, tries)

        // ...only after retry.
        store.retry(item.id)
        store.send("ana") { _, _, _ -> tries++ }
        assertEquals(1, tries)
        assertTrue(store.queued("ana").isEmpty())
    }

    @Test
    fun `forgets everything of one customer`() = runBlocking {
        store.replaceRecords(records("Milk"), "todos", "ana")
        store.enqueue("todo-form", mapOf("title" to "Eggs"), "ana")
        store.enqueue("todo-form", mapOf("title" to "Bread"), "ben")

        store.forget("ana")

        assertTrue(store.records("todos", "ana").isEmpty())
        assertTrue(store.queued("ana").isEmpty())
        assertEquals(1, store.queued("ben").size)
    }

    @Test
    fun `reads an unreachable server as offline`() {
        assertTrue(DeviceStore.isUnreachable(BdTransportException(IOException("timeout"))))
        assertTrue(!DeviceStore.isUnreachable(BdHttpException(500, "x")))
    }
}
