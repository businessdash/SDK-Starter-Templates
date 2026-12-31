package app.bd

import io.ktor.client.request.get
import io.ktor.client.request.header
import io.ktor.client.statement.bodyAsBytes
import io.ktor.http.HttpHeaders
import java.io.File
import java.net.URI
import java.util.UUID
import kotlin.math.abs
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/** A business's logos as the dashboard has them now. */
@Serializable
public data class BdBranding(
    val siteName: String? = null,
    val orgName: String? = null,
    /** The website's logo (Site Builder). */
    val logoUrl: String? = null,
    val faviconUrl: String? = null,
    /** The organization's square picture (Settings → Organization). */
    val orgIcon: String? = null,
    /** The company profile's logo. */
    val companyLogoUrl: String? = null,
) {
    /** The business's name, for TalkBack. */
    val name: String? get() = orgName ?: siteName

    /**
     * Where a logo is, or the nearest thing to it when that one isn't set.
     * Only https: a logo drawn in an app shouldn't be changeable on the way.
     */
    public fun urlFor(logo: BdLogoKind): String? = when (logo) {
        BdLogoKind.App -> listOf(orgIcon, faviconUrl, companyLogoUrl, logoUrl)
        BdLogoKind.Company -> listOf(companyLogoUrl, logoUrl, orgIcon)
        BdLogoKind.Website -> listOf(logoUrl, companyLogoUrl, orgIcon)
    }.firstOrNull { url ->
        val address = url?.let { runCatching { URI(it) }.getOrNull() }
        address?.scheme.equals("https", ignoreCase = true) && !address?.host.isNullOrEmpty()
    }
}

public enum class BdLogoKind {
    /** The square one, as an app icon is: the organization's picture. */
    App,

    /** The company's full logo. */
    Company,

    /** The website's logo, when a site has its own. */
    Website,
}

/** What [BdClient.branding] and the logo cache read. */
public suspend fun BdClient.branding(): BdBranding = get(sitePath("branding"))

/**
 * Keeps a business's logos in [directory] and up to date with the dashboard.
 *
 * What was last seen is there at once, with no connection too. A check asks
 * Business Dash which logos there are now, downloads the ones that changed,
 * and removes the ones that were taken off. A check that fails changes nothing.
 *
 * On Android, `BdLogo` (:bd-brand) is the composable on top of this.
 */
public class BdLogoCache(private val directory: File) {
    @Serializable
    private data class Kept(val name: String, val etag: String? = null)

    @Serializable
    private data class Index(
        val branding: BdBranding,
        val checkedAt: Long,
        /** By address, so two logos that are the same picture are one file. */
        val files: Map<String, Kept>,
    )

    private val json = Json { ignoreUnknownKeys = true }
    private val checking = Mutex()

    /** Checks finished, so a caller that waited can tell one ran meanwhile. */
    @Volatile
    private var checks = 0

    /** The logos as last seen for a site. Reads the disk. */
    public fun branding(siteId: String): BdBranding? = index(siteId)?.branding

    /** A logo's picture (PNG, JPEG, WebP…) as last seen, or null. Reads the disk. */
    public fun bytes(logo: BdLogoKind, siteId: String): ByteArray? {
        val index = index(siteId) ?: return null
        val file = index.files[index.branding.urlFor(logo)] ?: return null
        return runCatching { File(folder(siteId), file.name).readBytes() }.getOrNull()
    }

    /**
     * Bring the kept logos up to date. True when something changed.
     *
     * Checks at most once per [ifOlderThanMs]; a call made while one is running
     * waits and then finds it's done, so ten logos on a screen are one request.
     */
    public suspend fun refresh(client: BdClient, ifOlderThanMs: Long = 5 * 60_000L): Boolean {
        if (client.siteId.isEmpty()) return false
        val seen = checks
        return withContext(Dispatchers.IO) {
            checking.withLock {
                // Whoever waited for a check draws again too: what's kept may have changed.
                if (checks != seen) return@withLock true
                val last = index(client.siteId)?.checkedAt
                if (last != null && abs(System.currentTimeMillis() - last) < ifOlderThanMs) return@withLock false
                check(client).also { checks++ }
            }
        }
    }

    private suspend fun check(client: BdClient): Boolean {
        val siteId = client.siteId
        val before = index(siteId)
        val branding = try {
            client.branding()
        } catch (e: CancellationException) {
            throw e
        } catch (_: Exception) {
            return false
        }
        val folder = folder(siteId)
        if (!folder.isDirectory && !folder.mkdirs()) return false

        val urls = BdLogoKind.entries.mapNotNull(branding::urlFor).toSet()
        val files = mutableMapOf<String, Kept>()
        var changed = before?.branding != branding
        var complete = true
        for (url in urls) {
            val kept = before?.files?.get(url)
            val now = fetch(client, url, kept, folder)
            if (now == null) complete = false else if (now != kept) changed = true
            (now ?: kept)?.let { files[url] = it }
        }
        val known = before?.files?.values?.map { it.name }.orEmpty().toSet()
        // A new logo that didn't arrive: keep showing the old one, and ask again.
        if (before != null && files.size < urls.size) {
            files.values.filter { it.name !in known }.forEach { File(folder, it.name).delete() }
            return false
        }

        // Due again at once when a picture is missing.
        val index = Index(branding, if (complete) System.currentTimeMillis() else 0, files)
        val written = runCatching {
            val next = File(folder, "index.next")
            next.writeText(json.encodeToString(Index.serializer(), index))
            check(next.renameTo(File(folder, "index.json")))
        }
        if (written.isFailure) return false
        val wanted = files.values.map { it.name }.toSet()
        (known - wanted).forEach { File(folder, it).delete() }
        return changed
    }

    /** [kept] itself when the picture is the same, a new file when it isn't, null when it couldn't be had. */
    private suspend fun fetch(client: BdClient, url: String, kept: Kept?, folder: File): Kept? {
        val stillThere = kept != null && File(folder, kept.name).isFile
        return try {
            // Not `client.get`: a file's address isn't ours, so it never gets the key.
            val response = client.http.get(url) {
                if (stillThere) kept?.etag?.let { header(HttpHeaders.IfNoneMatch, it) }
            }
            if (response.status.value == 304 && stillThere) return kept
            val type = response.headers[HttpHeaders.ContentType].orEmpty()
            if (response.status.value != 200 || !type.startsWith("image/")) return null
            val bytes = response.bodyAsBytes()
            if (bytes.isEmpty() || bytes.size > MAX_BYTES) return null
            if (kept != null && stillThere && File(folder, kept.name).readBytes().contentEquals(bytes)) return kept
            val file = Kept("${UUID.randomUUID()}.logo", response.headers[HttpHeaders.ETag])
            File(folder, file.name).writeBytes(bytes)
            file
        } catch (e: CancellationException) {
            throw e
        } catch (_: Exception) {
            null
        }
    }

    // A site id is a UUID; anything else can't name a path outside this folder.
    private fun folder(siteId: String) = File(directory, siteId.filter { it.isLetterOrDigit() || it == '-' })

    private fun index(siteId: String): Index? = runCatching {
        json.decodeFromString(Index.serializer(), File(folder(siteId), "index.json").readText())
    }.getOrNull()

    private companion object {
        /** A logo is small. Anything bigger is a mistake, and isn't kept. */
        const val MAX_BYTES = 5 * 1024 * 1024
    }
}
