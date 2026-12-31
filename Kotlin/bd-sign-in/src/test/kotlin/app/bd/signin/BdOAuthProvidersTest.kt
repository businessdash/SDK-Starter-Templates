package app.bd.signin

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertSame
import kotlin.test.assertTrue

/** bd.oauthProviders: which "Continue with …" buttons the app shows. */
class BdOAuthProvidersTest {
    @Test fun readsASettingInTheScreensOrder() {
        assertEquals(
            listOf(BdOAuthProvider.Apple, BdOAuthProvider.Google, BdOAuthProvider.Discord),
            BdOAuthProvider.parse("google, apple,DISCORD"),
        )
        assertEquals(listOf(BdOAuthProvider.GitHub), BdOAuthProvider.parse("github myspace"))
        // Not available yet: a setting that names them adds nothing.
        assertEquals(
            emptyList(),
            BdOAuthProvider.parse("vercel, Microsoft linkedin,slack xero"),
        )
    }

    @Test fun knowsOnlyTheAvailableProviders() {
        assertEquals(listOf("apple", "google", "github", "discord"), BdOAuthProvider.entries.map { it.wire })
        assertEquals(null, BdOAuthProvider.fromWire("microsoft"))
        assertEquals(null, BdOAuthProvider.fromWire("friendster"))
    }

    @Test fun unsetOrEmptyIsNone() {
        for (off in listOf(null, "", "none", " , ")) {
            assertTrue(BdOAuthProvider.parse(off).isEmpty())
        }
    }

    @Test fun filtersWhatBdOffers() {
        val offered = BdSignInOptions(apple = true, google = true, oauth = BdOAuthProvider.entries.toList())
        assertSame(offered, offered.allowing(null))
        val chosen = offered.allowing(listOf(BdOAuthProvider.Google, BdOAuthProvider.Discord))
        assertFalse(chosen.apple)
        assertTrue(chosen.google)
        assertEquals(listOf(BdOAuthProvider.Google, BdOAuthProvider.Discord), chosen.oauth)
        val none = offered.allowing(emptyList())
        assertFalse(none.apple || none.google)
        assertTrue(none.oauth.isEmpty())
    }
}
