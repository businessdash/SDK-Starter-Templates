package app.bd.brand

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.tween
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.unit.dp
import app.bd.BdClient
import app.bd.BdLogoKind
import kotlinx.coroutines.delay

/**
 * The loading screen: the business's own logo, with a spinner if it takes more
 * than a moment.
 *
 * It follows the launch screen in the same place and color, so one runs into
 * the other. The logo is the last one the dashboard showed, kept on the
 * device; before there is one it's [placeholder], the launch screen's picture.
 *
 * On a watch the logo is smaller and the spinner runs around the edge of the
 * screen, since there's no room under the logo.
 */
@Composable
public fun BdLoadingScreen(
    client: BdClient?,
    background: Color,
    spinner: Color,
    modifier: Modifier = Modifier,
    placeholder: @Composable () -> Unit = {},
) {
    // A spinner that flashes by is worse than none.
    var slow by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        delay(600)
        slow = true
    }
    val shown by animateFloatAsState(if (slow) 1f else 0f, label = "spinner")
    BoxWithConstraints(
        modifier
            .fillMaxSize()
            .background(background)
            // Nothing underneath takes a tap meant for what can't be seen yet.
            .pointerInput(Unit) { awaitPointerEventScope { while (true) awaitPointerEvent().changes.forEach { it.consume() } } }
            .clearAndSetSemantics { contentDescription = "Loading" },
        contentAlignment = Alignment.Center,
    ) {
        val across = minOf(maxWidth, maxHeight)
        val watch = across < WATCH
        val logo = if (watch) across * 0.4f else LOGO
        BdLogo(
            BdLogoKind.App,
            client,
            Modifier.size(logo).clip(RoundedCornerShape(logo * 0.22f)),
            placeholder = placeholder,
        )
        Spinner(
            spinner,
            if (watch) Modifier.padding(4.dp).size(across - 8.dp).alpha(shown)
            else Modifier.offset(y = logo / 2 + 40.dp).size(28.dp).alpha(shown),
        )
    }
}

/**
 * [content] under the loading screen until it's ready.
 *
 * It lifts after [limitMs] whatever happens, so a slow connection never keeps
 * someone out of an app that works without one, and it stays away once lifted.
 */
@Composable
public fun BdLoading(
    loading: Boolean,
    client: BdClient?,
    background: Color,
    spinner: Color,
    limitMs: Long = 4_000,
    placeholder: @Composable () -> Unit = {},
    content: @Composable () -> Unit,
) {
    var lifted by rememberSaveable { mutableStateOf(false) }
    LaunchedEffect(loading) {
        if (loading) delay(limitMs)
        lifted = true
    }
    val covered = loading && !lifted
    Box(Modifier.fillMaxSize()) {
        Box(if (covered) Modifier.fillMaxSize().clearAndSetSemantics { } else Modifier.fillMaxSize()) { content() }
        AnimatedVisibility(covered, enter = EnterTransition.None, exit = fadeOut(tween(250))) {
            BdLoadingScreen(client, background, spinner, placeholder = placeholder)
        }
    }
}

/** Material's own needs Material, which this module leaves to the app. */
@Composable
private fun Spinner(color: Color, modifier: Modifier) {
    val turn by rememberInfiniteTransition(label = "spinner").animateFloat(
        initialValue = 0f,
        targetValue = 360f,
        animationSpec = infiniteRepeatable(tween(900, easing = LinearEasing)),
        label = "turn",
    )
    Canvas(modifier) {
        val width = 3.dp.toPx()
        drawArc(
            color = color,
            startAngle = turn,
            sweepAngle = 270f,
            useCenter = false,
            topLeft = Offset(width / 2, width / 2),
            size = Size(size.width - width, size.height - width),
            style = Stroke(width, cap = StrokeCap.Round),
        )
    }
}

private val LOGO = 120.dp

/** Watches are about 190 to 230 dp across; no phone is this small. */
private val WATCH = 280.dp
