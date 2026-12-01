// [bd-file:devicestore]
package app.bdstarter.devicestore

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import androidx.room.Dao
import androidx.room.Database
import androidx.room.Entity
import androidx.room.Index
import androidx.room.Insert
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.Transaction
import app.bd.BdAccessRejectedException
import app.bd.BdDecodingException
import app.bd.BdException
import app.bd.BdHttpException
import app.bd.BdTransportException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.sync.Mutex
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import org.json.JSONObject
import java.io.IOException
import java.util.UUID

/**
 * The device store: the sync manager this app was made with.
 *
 * It keeps, in Room (SQLite) on this device:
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
 */
class DeviceStore(database: DeviceStoreDatabase) {
    private val dao = database.dao()
    private val sending = Mutex()

    // Records

    /** The copy of [objectName]'s records saved for [owner], in the order BusinessDash listed them. */
    suspend fun records(objectName: String, owner: String): List<JsonElement> =
        dao.records(owner, objectName).mapNotNull { runCatching { Json.parseToJsonElement(it.json) }.getOrNull() }

    /** Replaces [owner]'s copy of [objectName] with what BusinessDash just sent. */
    suspend fun replaceRecords(records: List<JsonElement>, objectName: String, owner: String) {
        dao.replaceRecords(
            owner,
            objectName,
            records.mapIndexed { position, record ->
                val id = ((record as? JsonObject)?.get("id") as? JsonPrimitive)?.contentOrNull ?: "#$position"
                StoredRecord(owner, objectName, id, position, record.toString())
            },
        )
    }

    // Queued submissions

    /** [owner]'s submissions BusinessDash doesn't have yet, oldest first; [form] narrows them to one form. */
    suspend fun queued(owner: String, form: String? = null): List<QueuedItem> =
        dao.queued(owner).filter { form == null || it.form == form }.map(QueuedSubmission::toItem)

    /** How many of [owner]'s submissions are waiting to be sent (not counting refused ones). */
    fun unsentCount(owner: String): Flow<Int> = dao.unsentCount(owner)

    /** Saves a submission on the device. Send it with [send]. */
    suspend fun enqueue(form: String, data: Map<String, String>, owner: String): QueuedItem {
        val row = QueuedSubmission(
            id = UUID.randomUUID().toString(),
            owner = owner,
            form = form,
            data = JSONObject(data).toString(),
            queuedAt = System.currentTimeMillis(),
        )
        dao.insert(row)
        return row.toItem()
    }

    /** Takes a submission off the queue without sending it. */
    suspend fun remove(id: String) = dao.remove(id)

    /** Puts a refused submission back in line to be sent again. */
    suspend fun retry(id: String) = dao.retry(id)

    /**
     * Sends [owner]'s queued submissions, oldest first, each with its queue id
     * as the Idempotency-Key so a resend after a lost reply can't store it
     * twice. Stops at the first one that couldn't reach BusinessDash; the rest
     * wait for the next try. One BusinessDash refused (it broke the form's
     * rules) is kept with the reason and not sent again until [retry].
     */
    suspend fun send(
        owner: String,
        submit: suspend (form: String, data: Map<String, String>, idempotencyKey: String) -> Unit,
    ): SendResult {
        if (!sending.tryLock()) return SendResult()
        try {
            var result = SendResult()
            for (row in dao.queued(owner).filter { it.refusal == null }) {
                dao.noteAttempt(row.id)
                try {
                    submit(row.form, row.toItem().data, row.id)
                    dao.remove(row.id)
                    result = result.copy(sent = result.sent + 1)
                } catch (_: BdDecodingException) {
                    // A 2xx with a body this version doesn't read: BusinessDash has it.
                    dao.remove(row.id)
                    result = result.copy(sent = result.sent + 1)
                } catch (error: Exception) {
                    if (error is CancellationException) throw error
                    if (isWorthRetrying(error)) return result.copy(waiting = true)
                    dao.refuse(row.id, error.message ?: "BusinessDash refused it.")
                    result = result.copy(refused = result.refused + 1)
                }
            }
            return result
        } finally {
            sending.unlock()
        }
    }

    // Signing out

    /** Forgets everything kept for [owner]: their saved records and anything they queued that BusinessDash doesn't have yet. */
    suspend fun forget(owner: String) = dao.forget(owner)

    companion object {
        /** The store on disk, kept between launches. */
        fun open(context: Context): DeviceStore = DeviceStore(
            Room.databaseBuilder(context.applicationContext, DeviceStoreDatabase::class.java, "businessdash-device-store").build(),
        )

        /** Kept in memory only; for tests and previews. */
        fun inMemory(context: Context): DeviceStore = DeviceStore(
            Room.inMemoryDatabaseBuilder(context.applicationContext, DeviceStoreDatabase::class.java).build(),
        )

        /** The request never reached BusinessDash (no network, airplane mode, a timeout): read the saved copy instead. */
        fun isUnreachable(error: Throwable): Boolean = error is BdTransportException || error is IOException

        /** Worth sending again later: BusinessDash couldn't be reached, was busy, or the plan needs attention. Anything else is a refusal. */
        fun isWorthRetrying(error: Throwable): Boolean = when (error) {
            is BdHttpException -> error.status == 408 || error.status == 429 || error.status >= 500
            is BdAccessRejectedException -> true
            is BdException -> isUnreachable(error)
            else -> isUnreachable(error)
        }
    }
}

/** What one [DeviceStore.send] did. */
data class SendResult(val sent: Int = 0, val refused: Int = 0, val waiting: Boolean = false)

/** A submission waiting on this device. [id] is also its Idempotency-Key. */
data class QueuedItem(
    val id: String,
    val form: String,
    val data: Map<String, String>,
    val queuedAt: Long,
    /** Why BusinessDash refused it; null while it's waiting to be sent. */
    val refusal: String?,
)

/** Whether the device has a network now; a new value on every change. */
fun Context.networkAvailable(): Flow<Boolean> = callbackFlow {
    val manager = getSystemService(ConnectivityManager::class.java)
    val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            trySend(true)
        }

        override fun onLost(network: Network) {
            trySend(false)
        }
    }
    trySend(manager.activeNetwork != null)
    manager.registerDefaultNetworkCallback(callback)
    awaitClose { manager.unregisterNetworkCallback(callback) }
}.distinctUntilChanged()

// Room

/** One custom-table record as BusinessDash sent it. */
@Entity(tableName = "stored_records", primaryKeys = ["owner", "objectName", "recordId"])
data class StoredRecord(
    val owner: String,
    val objectName: String,
    val recordId: String,
    val position: Int,
    val json: String,
)

/** A form submission BusinessDash doesn't have yet. [id] is sent as the Idempotency-Key. */
@Entity(tableName = "queued_submissions", indices = [Index("owner")])
data class QueuedSubmission(
    @PrimaryKey val id: String,
    val owner: String,
    val form: String,
    /** The fields, as JSON. */
    val data: String,
    val queuedAt: Long,
    val attempts: Int = 0,
    val refusal: String? = null,
) {
    fun toItem(): QueuedItem {
        val json = runCatching { JSONObject(data) }.getOrDefault(JSONObject())
        return QueuedItem(id, form, json.keys().asSequence().associateWith { json.optString(it) }, queuedAt, refusal)
    }
}

@Dao
abstract class DeviceStoreDao {
    @Query("SELECT * FROM stored_records WHERE owner = :owner AND objectName = :objectName ORDER BY position")
    abstract suspend fun records(owner: String, objectName: String): List<StoredRecord>

    @Query("DELETE FROM stored_records WHERE owner = :owner AND objectName = :objectName")
    protected abstract suspend fun deleteRecords(owner: String, objectName: String)

    @Insert
    protected abstract suspend fun insertRecords(records: List<StoredRecord>)

    @Transaction
    open suspend fun replaceRecords(owner: String, objectName: String, records: List<StoredRecord>) {
        deleteRecords(owner, objectName)
        insertRecords(records)
    }

    @Query("SELECT * FROM queued_submissions WHERE owner = :owner ORDER BY queuedAt, rowid")
    abstract suspend fun queued(owner: String): List<QueuedSubmission>

    @Query("SELECT COUNT(*) FROM queued_submissions WHERE owner = :owner AND refusal IS NULL")
    abstract fun unsentCount(owner: String): Flow<Int>

    @Insert
    abstract suspend fun insert(submission: QueuedSubmission)

    @Query("DELETE FROM queued_submissions WHERE id = :id")
    abstract suspend fun remove(id: String)

    @Query("UPDATE queued_submissions SET attempts = attempts + 1 WHERE id = :id")
    abstract suspend fun noteAttempt(id: String)

    @Query("UPDATE queued_submissions SET refusal = :refusal WHERE id = :id")
    abstract suspend fun refuse(id: String, refusal: String)

    @Query("UPDATE queued_submissions SET refusal = NULL WHERE id = :id")
    abstract suspend fun retry(id: String)

    @Query("DELETE FROM stored_records WHERE owner = :owner")
    protected abstract suspend fun forgetRecords(owner: String)

    @Query("DELETE FROM queued_submissions WHERE owner = :owner")
    protected abstract suspend fun forgetQueued(owner: String)

    @Transaction
    open suspend fun forget(owner: String) {
        forgetRecords(owner)
        forgetQueued(owner)
    }
}

@Database(entities = [StoredRecord::class, QueuedSubmission::class], version = 1, exportSchema = false)
abstract class DeviceStoreDatabase : RoomDatabase() {
    abstract fun dao(): DeviceStoreDao
}
