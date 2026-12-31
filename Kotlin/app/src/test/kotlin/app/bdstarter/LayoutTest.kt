package app.bdstarter

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.requiredWidth
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.test.assertHeightIsAtLeast
import androidx.compose.ui.test.assertWidthIsAtLeast
import androidx.compose.ui.test.getUnclippedBoundsInRoot
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.height
import androidx.compose.ui.unit.width
import app.bd.CartItem
import app.bd.Product
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

private const val LONG = "Donaudampfschifffahrtsgesellschaftskapitaensmuetze in Merino Wool"

/** The parts that used to break on a small phone, with large text, or side by side on a tablet. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(qualifiers = "w1200dp-h2000dp")
class LayoutTest {
    @get:Rule val compose = createComposeRule()

    private fun show(width: Dp, text: Float = 1f, content: @Composable () -> Unit) {
        val app = AppState(null, "v", RuntimeEnvironment.getApplication().getSharedPreferences("bd-layout-test", 0), returnScheme = "app.bdstarter")
        compose.setContent {
            val density = LocalDensity.current.density
            CompositionLocalProvider(LocalDensity provides Density(density, text), LocalApp provides app) {
                MaterialTheme { Column(Modifier.requiredWidth(width).verticalScroll(rememberScrollState())) { content() } }
            }
        }
    }

    @Test
    fun `a cart line keeps its buttons whole beside a long name and a big total`() {
        show(320.dp, text = 1.5f) {
            CartLine(CartItem("1", quantity = 120, productName = LONG, unitPrice = 1249999.0, subtotal = 149999880.0), "USD", onQuantity = {}) {}
        }
        val remove = compose.onNodeWithText("Remove", useUnmergedTree = true).getUnclippedBoundsInRoot()
        assertTrue("Remove is one line, not a letter per line: $remove", remove.width > remove.height)
        val total = compose.onNodeWithText("$149,999,880.00").getUnclippedBoundsInRoot()
        assertTrue("The total is on one line: $total", total.width > total.height * 3)
        for (label in listOf("One fewer", "One more")) {
            compose.onNodeWithContentDescription(label, useUnmergedTree = true).assertExists()
        }
    }

    @Test
    fun `a product card's save buttons are big enough to tap, clear of the badges`() {
        show(138.dp) {
            ProductCard(
                Product(id = "p", name = LONG, cheapestPriceCents = 124999900, comparePriceCents = 156249875, isBestSeller = true, isOnSale = true),
                Modifier.width(138.dp),
            )
        }
        val badge = compose.onNodeWithText("Best seller", useUnmergedTree = true).getUnclippedBoundsInRoot()
        for (label in listOf("Save to wishlist", "Compare")) {
            val button = compose.onNodeWithContentDescription(label).assertWidthIsAtLeast(40.dp).assertHeightIsAtLeast(40.dp)
            assertTrue("$label covers the badge", button.getUnclippedBoundsInRoot().left >= badge.right)
        }
        val was = compose.onNodeWithText("$1,562,498.75", useUnmergedTree = true).getUnclippedBoundsInRoot()
        assertTrue("The old price is on one line: $was", was.width > was.height * 2)
    }
}
