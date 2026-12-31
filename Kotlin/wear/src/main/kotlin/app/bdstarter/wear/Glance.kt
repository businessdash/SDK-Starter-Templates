package app.bdstarter.wear

import android.graphics.Bitmap
import android.graphics.Canvas
import kotlinx.coroutines.withTimeoutOrNull

/** What the watch shows outside the app: how many alerts there are and the newest, or why there are none. */
sealed interface Glance {
    data class Alerts(val count: Int, val newest: String) : Glance
    data class Note(val text: String, val button: String = "Open") : Glance
}

/** From what the app last read, so the watch face never waits for the network. */
fun glance(state: WearState): Glance {
    val alerts = state.alerts
    return when {
        !state.hasKeys -> Glance.Note("Add your BusinessDash keys.")
        !state.isSignedIn -> Glance.Note("Connect this watch to see your alerts.", "Connect")
        alerts == null -> Glance.Note("Couldn't load your alerts.")
        alerts.isEmpty() -> Glance.Note("You're all caught up.")
        else -> Glance.Alerts(alerts.size, alerts.first().title)
    }
}

/** Reads the alerts first when nobody has since the watch started. */
suspend fun freshGlance(model: AlertsModel): Glance {
    // The watch gives a tile about ten seconds.
    if (model.state.value.alerts == null) withTimeoutOrNull(8_000) { model.load() }
    return glance(model.state.value)
}

const val LOGO_SIDE = 96

/** The logo as a small square: it goes to the watch face in one piece with the rest. */
fun small(logo: Bitmap): Bitmap {
    val scale = LOGO_SIDE.toFloat() / maxOf(logo.width, logo.height)
    val width = (logo.width * scale).toInt().coerceAtLeast(1)
    val height = (logo.height * scale).toInt().coerceAtLeast(1)
    val square = Bitmap.createBitmap(LOGO_SIDE, LOGO_SIDE, Bitmap.Config.ARGB_8888)
    Canvas(square).drawBitmap(
        Bitmap.createScaledBitmap(logo, width, height, true),
        (LOGO_SIDE - width) / 2f,
        (LOGO_SIDE - height) / 2f,
        null,
    )
    return square
}
