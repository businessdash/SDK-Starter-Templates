package app.bdstarter

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.material3.Badge
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/** The full width on a phone; on a tablet, a column no wider than [max] in the middle. */
fun Modifier.pageWidth(max: Dp = 720.dp): Modifier = fillMaxWidth().wrapContentWidth().widthIn(max = max).fillMaxWidth()

/** Green for "it worked", light enough to read in dark mode. */
@Composable
fun okColor(): Color = if (isSystemInDarkTheme()) Color(0xFF81C784) else Color(0xFF2E7D32)

/** A count on an icon. It stops growing with the text size where it would cover the icon beside it. */
@Composable
fun CountBadge(count: Int) {
    val density = LocalDensity.current
    CompositionLocalProvider(LocalDensity provides Density(density.density, density.fontScale.coerceAtMost(1.3f))) {
        Badge { Text("$count") }
    }
}
