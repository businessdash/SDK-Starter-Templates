package app.bdstarter.wear

import android.content.Context
import android.os.Build
import androidx.core.content.edit
import app.bd.AnswerBox
import app.bd.AnswerStorage
import app.bd.BdClient
import java.io.IOException

/**
 * The watch's own connection to BusinessDash, with the keys in
 * `local.properties`. Null until they're filled in, and the app says so.
 */
object WearBd {
    // ⚠️ Publishable token only: BuildConfig values land in the APK, where
    // `strings` finds them. BdClient refuses anything but pk_.
    val client: BdClient? by lazy {
        if (BuildConfig.BD_SITE_ID.isEmpty() || BuildConfig.BD_PK.isEmpty()) null
        else BdClient(
            host = BuildConfig.BD_HOST,
            publishableKey = BuildConfig.BD_PK,
            siteId = BuildConfig.BD_SITE_ID,
        )
    }

    @Volatile
    private var made: AlertsModel? = null

    /** One for the process: the app, the tile, the notifications and the background work share it. */
    fun model(context: Context): AlertsModel = made ?: synchronized(this) {
        made ?: context.applicationContext.let { app ->
            AlertsModel(
                client = client,
                session = KeystoreSession(app),
                box = AnswerBox(PrefsAnswers(app)),
                deviceName = Build.MODEL ?: "Watch",
                onAnswered = { SendAnswers.schedule(app) },
                onChanged = { alerts -> Notices.clearAllBut(app, alerts); refreshFaces(app) },
            ).also { made = it }
        }
    }
}

/** Answers kept on the watch until BusinessDash has them. */
private class PrefsAnswers(context: Context) : AnswerStorage {
    private val prefs = context.getSharedPreferences("bd-answers", Context.MODE_PRIVATE)

    override fun read(): String? = prefs.getString("answers", null)

    // Waits for the disk: "Saved" has to be true when the screen says it.
    override fun write(text: String) {
        if (!prefs.edit().putString("answers", text).commit()) throw IOException("The watch couldn't save it.")
    }
}

/** Which alerts this watch has shown, so each one buzzes once. */
class SeenAlerts(context: Context) {
    private val prefs = context.getSharedPreferences("bd-seen", Context.MODE_PRIVATE)

    /** The ones of [keys] that are new here. Forgets every other. */
    fun note(keys: List<String>): Set<String> {
        val before = prefs.getStringSet("seen", null).orEmpty()
        prefs.edit { putStringSet("seen", keys.toSet()) }
        return keys.toSet() - before
    }
}
