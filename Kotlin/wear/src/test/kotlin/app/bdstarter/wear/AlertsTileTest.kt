package app.bdstarter.wear

import androidx.wear.protolayout.DeviceParametersBuilders
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class AlertsTileTest {
    private val watch = DeviceParametersBuilders.DeviceParameters.Builder()
        .setScreenWidthDp(192)
        .setScreenHeightDp(192)
        .setScreenDensity(2f)
        .setScreenShape(DeviceParametersBuilders.SCREEN_SHAPE_ROUND)
        .build()

    @Test
    fun showsTheNewestAlertAndOpensTheApp() = runBlocking {
        val front = freshGlance(model(FakeBd("customer/alerts" to ALERTS)))
        assertEquals(Glance.Alerts(2, "14 Oak St"), front)
        val drawn = tileLayout(RuntimeEnvironment.getApplication(), watch, front).toString()
        assertTrue(drawn, "14 Oak St" in drawn && "2 alerts" in drawn)
        assertTrue(drawn, MainActivity::class.java.name in drawn)
    }

    @Test
    fun saysWhyThereAreNone() = runBlocking {
        val none = """{"alerts":[],"unread":0}"""
        assertEquals(Glance.Note("You're all caught up."), freshGlance(model(FakeBd("customer/alerts" to none))))
        assertEquals(Glance.Note("Couldn't load your alerts."), freshGlance(model(FakeBd())))
        assertEquals("Connect", (freshGlance(model(FakeBd(), FakeSession())) as Glance.Note).button)
        assertTrue(freshGlance(model(null)) is Glance.Note)
    }
}
