package app.bd.brand

import android.content.Context
import android.graphics.BitmapFactory
import androidx.compose.foundation.Image
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import app.bd.BdClient
import app.bd.BdLogoCache
import app.bd.BdLogoKind
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * The business's logo, kept on the device and up to date with the dashboard.
 *
 * ```kotlin
 * BdLogo(BdLogoKind.App, client, Modifier.size(32.dp))
 *
 * BdLogo(BdLogoKind.Company, client, Modifier.height(40.dp)) {
 *     // Your own until there's one to show.
 *     Image(painterResource(R.drawable.logo), contentDescription = "Acme")
 * }
 * ```
 *
 * It shows the last logo it saw, then checks for a newer one when it appears
 * and each time the app comes to the front, five minutes apart at most. A new
 * logo replaces the old one everywhere it's on screen, with no app update.
 * (The launcher icon is part of the app and can't change this way: it takes a
 * new version.)
 *
 * [client] is null for an app with no keys yet, which shows [placeholder].
 */
@Composable
public fun BdLogo(
    kind: BdLogoKind,
    client: BdClient?,
    modifier: Modifier = Modifier,
    contentScale: ContentScale = ContentScale.Fit,
    placeholder: @Composable () -> Unit = {},
) {
    val logo = rememberBdLogo(kind, client)
    if (logo == null) placeholder()
    else Image(logo.image, contentDescription = logo.name, modifier = modifier, contentScale = contentScale)
}

/** A logo ready to draw, with the business's name for screen readers. */
public class BdLogoImage internal constructor(public val image: ImageBitmap, public val name: String)

/** The picture behind [BdLogo], for a place that takes one. Null until there is one. */
@Composable
public fun rememberBdLogo(kind: BdLogoKind, client: BdClient?): BdLogoImage? {
    if (client == null || LocalInspectionMode.current) return null
    val cache = BdLogos.cache(LocalContext.current)
    val version = BdLogos.version
    var logo by remember(kind, client.siteId) { mutableStateOf<BdLogoImage?>(null) }

    LaunchedEffect(kind, client.siteId, version) {
        logo = withContext(Dispatchers.IO) { BdLogos.read(cache, kind, client.siteId) }
    }
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(client, owner) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            if (cache.refresh(client)) BdLogos.version++
        }
    }
    return logo
}

/**
 * The logos [BdLogo] keeps on this device, for a place Compose doesn't draw: a
 * watch tile, a widget, a notification. Call [BdLogoCache.refresh] there first
 * if the app may not have been opened for a while.
 */
public fun bdLogoCache(context: Context): BdLogoCache = BdLogos.cache(context)

/** One cache for the app, so every logo on screen changes together. */
private object BdLogos {
    var version by mutableIntStateOf(0)
    private var cache: BdLogoCache? = null

    fun cache(context: Context): BdLogoCache = cache ?: synchronized(this) {
        // filesDir rather than cacheDir, which Android may empty: the logo is
        // what an app shows first, connection or not.
        cache ?: BdLogoCache(File(context.applicationContext.filesDir, "businessdash/logos")).also { cache = it }
    }

    /** At most about 1,024 pixels across, whatever was uploaded. */
    fun read(cache: BdLogoCache, kind: BdLogoKind, siteId: String): BdLogoImage? {
        val bytes = cache.bytes(kind, siteId) ?: return null
        val size = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, size)
        var sample = 1
        while (maxOf(size.outWidth, size.outHeight) / sample > 1024) sample *= 2
        val options = BitmapFactory.Options().apply { inSampleSize = sample }
        val bitmap = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options) ?: return null
        return BdLogoImage(bitmap.asImageBitmap(), cache.branding(siteId)?.name ?: "Logo")
    }
}
