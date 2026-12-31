package app.bdstarter.wear

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.concurrent.futures.SuspendToFutureAdapter
import androidx.wear.protolayout.ActionBuilders
import androidx.wear.protolayout.DeviceParametersBuilders.DeviceParameters
import androidx.wear.protolayout.DimensionBuilders.dp
import androidx.wear.protolayout.DimensionBuilders.expand
import androidx.wear.protolayout.LayoutElementBuilders.Image
import androidx.wear.protolayout.LayoutElementBuilders.LayoutElement
import androidx.wear.protolayout.ModifiersBuilders.Clickable
import androidx.wear.protolayout.ResourceBuilders
import androidx.wear.protolayout.ResourceBuilders.ImageResource
import androidx.wear.protolayout.ResourceBuilders.Resources
import androidx.wear.protolayout.TimelineBuilders.Timeline
import androidx.wear.protolayout.material3.materialScope
import androidx.wear.protolayout.material3.primaryLayout
import androidx.wear.protolayout.material3.text
import androidx.wear.protolayout.material3.textEdgeButton
import androidx.wear.protolayout.material3.titleCard
import androidx.wear.protolayout.types.layoutString
import androidx.wear.tiles.RequestBuilders.ResourcesRequest
import androidx.wear.tiles.RequestBuilders.TileRequest
import androidx.wear.tiles.TileBuilders.Tile
import androidx.wear.tiles.TileService
import app.bd.BdLogoKind
import app.bd.brand.bdLogoCache
import com.google.common.util.concurrent.ListenableFuture
import kotlinx.coroutines.withTimeoutOrNull
import java.io.ByteArrayOutputStream

/** How many alerts there are and the newest one, a swipe from the watch face. */
class AlertsTile : TileService() {
    override fun onTileRequest(request: TileRequest): ListenableFuture<Tile> = SuspendToFutureAdapter.launchFuture {
        val client = WearBd.client
        val logos = bdLogoCache(this@AlertsTile)
        if (client != null) withTimeoutOrNull(2_000) { logos.refresh(client) }
        val front = freshGlance(WearBd.model(this@AlertsTile))
        Tile.Builder()
            // Changes with the logo, so the watch asks for the new picture.
            .setResourcesVersion(client?.let { logos.bytes(BdLogoKind.App, it.siteId) }.contentHashCode().toString())
            // The app asks for a new one whenever the alerts change.
            .setFreshnessIntervalMillis(60 * 60_000L)
            .setTileTimeline(Timeline.fromLayoutElement(tileLayout(this@AlertsTile, request.deviceConfiguration, front)))
            .build()
    }

    override fun onTileResourcesRequest(request: ResourcesRequest): ListenableFuture<Resources> =
        SuspendToFutureAdapter.launchFuture {
            Resources.Builder().setVersion(request.version).addIdToImageMapping(LOGO, logoResource(this@AlertsTile)).build()
        }
}

fun tileLayout(context: Context, device: DeviceParameters, front: Glance): LayoutElement {
    val open = Clickable.Builder()
        .setId("open")
        .setOnClick(
            ActionBuilders.LaunchAction.Builder()
                .setAndroidActivity(
                    ActionBuilders.AndroidActivity.Builder()
                        .setPackageName(context.packageName)
                        .setClassName(MainActivity::class.java.name)
                        .build(),
                )
                .build(),
        )
        .build()
    return materialScope(context, device) {
        primaryLayout(
            titleSlot = { Image.Builder().setResourceId(LOGO).setWidth(dp(24f)).setHeight(dp(24f)).build() },
            mainSlot = {
                when (front) {
                    is Glance.Alerts -> titleCard(
                        onClick = open,
                        height = expand(),
                        title = { text(front.newest.layoutString, maxLines = 2) },
                        content = { text((if (front.count == 1) "1 alert" else "${front.count} alerts").layoutString) },
                    )
                    is Glance.Note -> text(front.text.layoutString, maxLines = 3)
                }
            },
            bottomSlot = { textEdgeButton(onClick = open) { text((if (front is Glance.Note) front.button else "Answer").layoutString) } },
        )
    }
}

private const val LOGO = "logo"

/** The logo from the dashboard, or the app's own until the watch has seen one. */
private fun logoResource(context: Context): ImageResource {
    val png = WearBd.client?.let { bdLogoCache(context).bytes(BdLogoKind.App, it.siteId) }?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }
        ?.let { logo -> ByteArrayOutputStream().also { small(logo).compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray() }
        ?: return ImageResource.Builder()
            .setAndroidResourceByResId(
                ResourceBuilders.AndroidImageResourceByResId.Builder().setResourceId(R.drawable.launch_logo).build(),
            )
            .build()
    return ImageResource.Builder()
        .setInlineResource(
            ResourceBuilders.InlineImageResource.Builder().setData(png).setWidthPx(LOGO_SIDE).setHeightPx(LOGO_SIDE).build(),
        )
        .build()
}
