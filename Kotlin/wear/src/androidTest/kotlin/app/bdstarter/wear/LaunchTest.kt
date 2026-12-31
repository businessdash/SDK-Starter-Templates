package app.bdstarter.wear

import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import org.junit.Rule
import org.junit.Test

/** Opens the app the way a customer does, on an emulator or a watch. */
@OptIn(ExperimentalTestApi::class)
class LaunchTest {
    @get:Rule
    val screen = createAndroidComposeRule<MainActivity>()

    @Test
    fun opensOnTheAlerts() {
        // "Not connected yet" until local.properties has your keys.
        screen.waitUntilAtLeastOneExists(hasText("Alerts") or hasText("Connect your watch") or hasText("Not connected yet"), 10_000)
    }
}
