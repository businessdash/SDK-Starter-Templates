package app.bd

import io.ktor.client.engine.mock.MockEngine
import io.ktor.client.engine.mock.respond
import io.ktor.client.engine.mock.respondError
import io.ktor.http.HttpHeaders
import io.ktor.http.HttpStatusCode
import io.ktor.http.headersOf
import java.io.File
import java.nio.file.Files
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.test.runTest

/** The same rules as the Swift kit's LogoCacheTests. */
class LogoCacheTest {
    private val directory: File = Files.createTempDirectory("logos").toFile()

    /** What the dashboard has; null means no connection. */
    private var branding: String? = "{}"

    /** Address → picture. The picture's text is its ETag too, as a file host's is. */
    private var pictures = mapOf<String, String>()
    private val asked = mutableListOf<String>()
    private val keysSentToFiles = mutableListOf<String>()

    private val client = BdClient(
        host = "https://bd.test",
        publishableKey = "pk_test",
        siteId = "site-1",
        engine = MockEngine { request ->
            val url = request.url.toString()
            if (request.url.host == "bd.test") {
                asked += "branding"
                val body = branding ?: return@MockEngine respondError(HttpStatusCode.ServiceUnavailable)
                return@MockEngine respond(body, headers = headersOf(HttpHeaders.ContentType, "application/json"))
            }
            request.headers[HttpHeaders.Authorization]?.let { keysSentToFiles += it }
            val picture = pictures[url]
            val status = when {
                picture == null -> HttpStatusCode.NotFound
                request.headers[HttpHeaders.IfNoneMatch] == picture -> HttpStatusCode.NotModified
                else -> HttpStatusCode.OK
            }
            asked += "${url.substringAfterLast('/')} ${status.value}"
            respond(
                if (status == HttpStatusCode.OK) picture.orEmpty() else "",
                status,
                headersOf(HttpHeaders.ContentType to listOf("image/png"), HttpHeaders.ETag to listOf(picture.orEmpty())),
            )
        },
    )

    private val cache = BdLogoCache(directory)

    private fun shown(logo: BdLogoKind, cache: BdLogoCache = this.cache) = cache.bytes(logo, "site-1")?.decodeToString()

    @AfterTest
    fun clean() {
        directory.deleteRecursively()
    }

    @Test
    fun `a logo changed in the dashboard replaces the one kept`() = runTest {
        branding = """{"orgIcon":"https://f.test/a.png","companyLogoUrl":"https://f.test/wide.png"}"""
        pictures = mapOf("https://f.test/a.png" to "old", "https://f.test/wide.png" to "wide", "https://f.test/b.png" to "new")
        assertTrue(cache.refresh(client))
        assertEquals("old", shown(BdLogoKind.App))
        assertEquals("wide", shown(BdLogoKind.Company))

        branding = """{"orgIcon":"https://f.test/b.png","companyLogoUrl":"https://f.test/wide.png"}"""
        assertTrue(cache.refresh(client, ifOlderThanMs = 0))
        assertEquals("new", shown(BdLogoKind.App))
        // The old picture is gone from the disk: two logos and the index.
        assertEquals(3, File(directory, "site-1").list()?.size)
        assertEquals(emptyList(), keysSentToFiles)
    }

    @Test
    fun `a new picture at the same address is noticed, an unchanged one isn't downloaded again`() = runTest {
        branding = """{"orgIcon":"https://f.test/a.png"}"""
        pictures = mapOf("https://f.test/a.png" to "one")
        cache.refresh(client)
        assertFalse(cache.refresh(client, ifOlderThanMs = 0))
        pictures = mapOf("https://f.test/a.png" to "two")
        assertTrue(cache.refresh(client, ifOlderThanMs = 0))
        assertEquals("two", shown(BdLogoKind.App))
        assertEquals(listOf("branding", "a.png 200", "branding", "a.png 304", "branding", "a.png 200"), asked)
    }

    @Test
    fun `with no connection the last logo stays, on a fresh launch too`() = runTest {
        branding = """{"orgIcon":"https://f.test/a.png","orgName":"Acme"}"""
        pictures = mapOf("https://f.test/a.png" to "kept")
        cache.refresh(client)
        branding = null
        val relaunched = BdLogoCache(directory)
        assertFalse(relaunched.refresh(client, ifOlderThanMs = 0))
        assertEquals("kept", shown(BdLogoKind.App, relaunched))
        assertEquals("Acme", relaunched.branding("site-1")?.name)
    }

    @Test
    fun `a new logo that can't be downloaded leaves the old one, and is tried again`() = runTest {
        branding = """{"orgIcon":"https://f.test/a.png"}"""
        pictures = mapOf("https://f.test/a.png" to "old")
        cache.refresh(client)
        branding = """{"orgIcon":"https://f.test/b.png"}"""
        assertFalse(cache.refresh(client, ifOlderThanMs = 0))
        assertEquals("old", shown(BdLogoKind.App))
        pictures = pictures + ("https://f.test/b.png" to "new")
        assertTrue(cache.refresh(client, ifOlderThanMs = 0))
        assertEquals("new", shown(BdLogoKind.App))
    }

    @Test
    fun `a logo removed in the dashboard goes`() = runTest {
        branding = """{"orgIcon":"https://f.test/a.png"}"""
        pictures = mapOf("https://f.test/a.png" to "old")
        cache.refresh(client)
        branding = """{"orgIcon":null}"""
        assertTrue(cache.refresh(client, ifOlderThanMs = 0))
        assertNull(shown(BdLogoKind.App))
    }

    @Test
    fun `checks within the interval, and many at once, are one request`() = runTest {
        branding = """{"orgIcon":"https://f.test/a.png"}"""
        pictures = mapOf("https://f.test/a.png" to "one")
        List(8) { async { cache.refresh(client) } }.awaitAll()
        cache.refresh(client)
        assertEquals(listOf("branding", "a.png 200"), asked)
    }

    @Test
    fun `each logo falls back to the nearest one, and only https counts`() {
        val one = BdBranding(logoUrl = "https://f.test/site.png", faviconUrl = "https://f.test/fav.png", orgIcon = "http://f.test/x.png")
        assertEquals("https://f.test/fav.png", one.urlFor(BdLogoKind.App))
        assertEquals("https://f.test/site.png", one.urlFor(BdLogoKind.Company))
        assertNull(BdBranding(orgIcon = "/api/f/x.png").urlFor(BdLogoKind.App))
    }
}
