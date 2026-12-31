package app.bdstarter.wear

import android.content.Context
// [app:complication]
import android.content.ComponentName
import androidx.wear.watchface.complications.datasource.ComplicationDataSourceUpdateRequester
// [/app:complication]
// [app:tile]
import androidx.wear.tiles.TileService
// [/app:tile]

/** Asks the watch to draw what it shows outside the app again. */
@Suppress("UNUSED_PARAMETER")
fun refreshFaces(context: Context) {
    // [app:tile]
    TileService.getUpdater(context).requestUpdate(AlertsTile::class.java)
    // [/app:tile]
    // [app:complication]
    ComplicationDataSourceUpdateRequester.create(context, ComponentName(context, AlertsComplication::class.java)).requestUpdateAll()
    // [/app:complication]
}
