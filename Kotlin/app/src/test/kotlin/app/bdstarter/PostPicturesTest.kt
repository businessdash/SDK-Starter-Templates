package app.bdstarter

import androidx.compose.material3.MaterialTheme
import androidx.compose.ui.test.getBoundsInRoot
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import app.bd.PostBlocks
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** A post's pictures at the width and side the writer picked. */
@RunWith(RobolectricTestRunner::class)
class PostPicturesTest {
    @get:Rule val compose = createComposeRule()

    private val html =
        """<figure><img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left">""" +
            """<figcaption>Our oven</figcaption></figure>""" +
            """<p>We bake from <strong>four</strong>.</p><h3>Small</h3><p>Two</p><h2>Next</h2>"""

    private fun show() = compose.setContent {
        MaterialTheme { PostBody(PostBlocks.from(html), "spring") }
    }

    @Test
    @Config(qualifiers = "w900dp-h2000dp")
    fun `on a tablet the text and smaller headings go around the picture`() {
        show()
        // One text beside the picture, a blank line between its parts.
        compose.onNodeWithText("We bake from four.\n\nSmall\n\nTwo").assertExists()
        assertTrue(compose.onAllNodesWithText("We bake from four.").fetchSemanticsNodes().isEmpty())
        // A section heading starts below it.
        compose.onNodeWithText("Next").assertExists()
        // The caption is under the picture, beside the text.
        val picture = compose.onNodeWithContentDescription("Oven").getBoundsInRoot()
        val caption = compose.onNodeWithText("Our oven").getBoundsInRoot()
        val words = compose.onNodeWithText("We bake from four.\n\nSmall\n\nTwo").getBoundsInRoot()
        assertTrue(caption.top >= picture.bottom)
        assertTrue(caption.right <= words.left)
    }

    @Test
    @Config(qualifiers = "w411dp-h2000dp")
    fun `on a phone the picture takes the width and the text follows it as usual`() {
        show()
        compose.onNodeWithText("We bake from four.").assertExists()
        compose.onNodeWithText("Small").assertExists()
        compose.onNodeWithText("Two").assertExists()
    }
}
