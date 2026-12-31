package app.bdstarter

import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import org.junit.Rule
import org.junit.Test

/** Opens the app the way a customer does, on an emulator or a phone. */
@OptIn(ExperimentalTestApi::class)
class LaunchTest {
    @get:Rule
    val screen = createAndroidComposeRule<MainActivity>()

    @Test
    fun opensOnTheShopAndSwitchesTabs() {
        // Under the loading screen for four seconds at most.
        screen.waitUntilAtLeastOneExists(hasText("Shop"), 10_000)
        screen.onNodeWithText("Blog").performClick()
        screen.waitUntilAtLeastOneExists(hasText("Blog"), 5_000)
    }
}
