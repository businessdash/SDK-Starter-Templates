package app.bdstarter.wear

import androidx.wear.watchface.complications.data.ComplicationType
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class AlertsComplicationTest {
    private fun drawn(type: ComplicationType, front: Glance = Glance.Alerts(2, "14 Oak St")) =
        complication(RuntimeEnvironment.getApplication(), type, front, logo = null, tap = null)

    @Test
    fun drawsEveryTypeItOffers() {
        for (type in listOf(ComplicationType.SHORT_TEXT, ComplicationType.LONG_TEXT, ComplicationType.SMALL_IMAGE)) {
            assertEquals(type, drawn(type)?.type)
            assertEquals(type, drawn(type, Glance.Note("You're all caught up."))?.type)
        }
        assertNull(drawn(ComplicationType.RANGED_VALUE))
    }
}
