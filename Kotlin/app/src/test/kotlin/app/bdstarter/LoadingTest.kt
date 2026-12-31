package app.bdstarter

import androidx.compose.material3.Text
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LoadingTest {
    @get:Rule val compose = createComposeRule()

    private fun show(loading: () -> Boolean) {
        compose.mainClock.autoAdvance = false
        compose.setContent { StarterLoading(loading(), client = null) { Text("Shop") } }
        compose.mainClock.advanceTimeBy(100)
    }

    @Test
    fun coversTheAppUntilItsReady() {
        var loading by mutableStateOf(true)
        show { loading }
        compose.onNodeWithContentDescription("Loading").assertIsDisplayed()
        compose.onNodeWithText("Shop").assertDoesNotExist()

        loading = false
        compose.mainClock.advanceTimeBy(1_000)
        compose.onNodeWithContentDescription("Loading").assertDoesNotExist()
        compose.onNodeWithText("Shop").assertIsDisplayed()
    }

    @Test
    fun neverKeepsSomeoneOutForLong() {
        show { true }
        compose.mainClock.advanceTimeBy(5_000)
        compose.onNodeWithContentDescription("Loading").assertDoesNotExist()
        compose.onNodeWithText("Shop").assertIsDisplayed()
    }
}
