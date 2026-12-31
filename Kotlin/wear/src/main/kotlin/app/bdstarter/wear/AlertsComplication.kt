package app.bdstarter.wear

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.graphics.BitmapFactory
import android.graphics.drawable.Icon
import androidx.wear.watchface.complications.data.ComplicationData
import androidx.wear.watchface.complications.data.ComplicationType
import androidx.wear.watchface.complications.data.LongTextComplicationData
import androidx.wear.watchface.complications.data.MonochromaticImage
import androidx.wear.watchface.complications.data.PlainComplicationText
import androidx.wear.watchface.complications.data.ShortTextComplicationData
import androidx.wear.watchface.complications.data.SmallImage
import androidx.wear.watchface.complications.data.SmallImageComplicationData
import androidx.wear.watchface.complications.data.SmallImageType
import androidx.wear.watchface.complications.datasource.ComplicationRequest
import androidx.wear.watchface.complications.datasource.SuspendingComplicationDataSourceService
import app.bd.BdLogoKind
import app.bd.brand.bdLogoCache
import kotlinx.coroutines.withTimeoutOrNull

/**
 * The alerts on the watch face: how many there are, the newest one, or the
 * business's logo, whichever the face has room for. A tap opens the app.
 */
class AlertsComplication : SuspendingComplicationDataSourceService() {
    override fun getPreviewData(type: ComplicationType): ComplicationData? =
        complication(this, type, Glance.Alerts(3, "14 Oak St"), logo = null, tap = null)

    override suspend fun onComplicationRequest(request: ComplicationRequest): ComplicationData? {
        val client = WearBd.client
        val logos = bdLogoCache(this)
        if (client != null) withTimeoutOrNull(2_000) { logos.refresh(client) }
        val front = freshGlance(WearBd.model(this))
        val logo = client?.let { logos.bytes(BdLogoKind.App, it.siteId) }
        val tap = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        return complication(this, request.complicationType, front, logo, tap)
    }
}

fun complication(context: Context, type: ComplicationType, front: Glance, logo: ByteArray?, tap: PendingIntent?): ComplicationData? {
    val icon = MonochromaticImage.Builder(Icon.createWithResource(context, R.drawable.launch_logo)).build()
    val said = PlainComplicationText.Builder(
        when (front) {
            is Glance.Alerts -> "${front.count} waiting. ${front.newest}"
            is Glance.Note -> front.text
        },
    ).build()
    return when (type) {
        ComplicationType.SHORT_TEXT -> {
            val short = if (front is Glance.Alerts) "${front.count}" else "0"
            ShortTextComplicationData.Builder(PlainComplicationText.Builder(short).build(), said)
                .setMonochromaticImage(icon)
                .setTapAction(tap)
                .build()
        }
        ComplicationType.LONG_TEXT -> {
            val text = if (front is Glance.Alerts) front.newest else "No alerts"
            LongTextComplicationData.Builder(PlainComplicationText.Builder(text).build(), said)
                .apply { if (front is Glance.Alerts) setTitle(PlainComplicationText.Builder("${front.count} waiting").build()) }
                .setMonochromaticImage(icon)
                .setTapAction(tap)
                .build()
        }
        ComplicationType.SMALL_IMAGE -> {
            val picture = logo?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }?.let(::small)
            val shown = picture?.let(Icon::createWithBitmap) ?: Icon.createWithResource(context, R.drawable.launch_logo)
            SmallImageComplicationData.Builder(
                SmallImage.Builder(shown, SmallImageType.ICON).build(),
                PlainComplicationText.Builder("Open your alerts").build(),
            ).setTapAction(tap).build()
        }
        else -> null
    }
}
