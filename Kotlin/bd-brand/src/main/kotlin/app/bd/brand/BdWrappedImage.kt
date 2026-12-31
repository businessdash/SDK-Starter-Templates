package app.bd.brand

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.isSpecified
import androidx.compose.ui.graphics.painter.Painter
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/** How much of the width a [BdWrappedImage]'s picture takes. */
public enum class BdWrappedImageSize(internal val fraction: Float) {
    Quarter(1 / 4f), Third(1 / 3f), Half(1 / 2f), TwoThirds(2 / 3f), ThreeQuarters(3 / 4f), Full(1f)
}

/** Where the picture sits. [Center] has no text beside it. */
public enum class BdWrappedImageSide { Start, End, Center }

/**
 * A picture with text wrapped around it: beside the picture first, then the
 * full width once it's past the bottom.
 *
 * ```kotlin
 * BdWrappedImage(
 *     painterResource(R.drawable.oven), contentDescription = "Our oven",
 *     text = "We bake from four in the morning…",
 *     style = MaterialTheme.typography.bodyLarge.copy(color = MaterialTheme.colorScheme.onSurface),
 * )
 * ```
 *
 * With less room than [collapseBelow], such as on a phone, the picture is full
 * width and the text goes under it. [aspectRatio] is width over height, for a
 * picture that doesn't know its size until it has loaded.
 */
@Composable
public fun BdWrappedImage(
    painter: Painter,
    contentDescription: String?,
    text: String,
    modifier: Modifier = Modifier,
    size: BdWrappedImageSize = BdWrappedImageSize.Half,
    side: BdWrappedImageSide = BdWrappedImageSide.End,
    style: TextStyle = TextStyle.Default,
    collapseBelow: Dp = 544.dp,
    aspectRatio: Float? = null,
) {
    BdWrappedImage(
        painter, contentDescription, AnnotatedString(text), modifier, size, side, style, collapseBelow, aspectRatio,
    )
}

/**
 * The same, for words with looks of their own: bold, a small heading, a link.
 * Their styles and links stay with them on both sides of the picture's
 * bottom. With no words it's the picture alone. A [caption] goes under the
 * picture, centered at its width, beside the words.
 */
@Composable
public fun BdWrappedImage(
    painter: Painter,
    contentDescription: String?,
    text: AnnotatedString,
    modifier: Modifier = Modifier,
    size: BdWrappedImageSize = BdWrappedImageSize.Half,
    side: BdWrappedImageSide = BdWrappedImageSide.End,
    style: TextStyle = TextStyle.Default,
    collapseBelow: Dp = 544.dp,
    aspectRatio: Float? = null,
    caption: AnnotatedString? = null,
    captionStyle: TextStyle = style,
) {
    BoxWithConstraints(modifier.fillMaxWidth()) {
        val roomy = maxWidth >= collapseBelow
        val pictureWidth = if (roomy) maxWidth * size.fraction else maxWidth
        val known = painter.intrinsicSize
        val ratio = aspectRatio ?: if (known.isSpecified && known.height > 0) known.width / known.height else 16 / 9f
        val captionLook = captionStyle.copy(textAlign = TextAlign.Center)
        val picture: @Composable (Modifier) -> Unit = {
            Column(it.width(pictureWidth)) {
                Image(painter, contentDescription, Modifier.fillMaxWidth().aspectRatio(ratio), contentScale = ContentScale.Crop)
                if (caption != null) BasicText(caption, Modifier.fillMaxWidth().padding(top = CAPTION_GAP), style = captionLook)
            }
        }

        if (!roomy || size == BdWrappedImageSize.Full || side == BdWrappedImageSide.Center) {
            Column {
                val alone = text.isEmpty()
                picture(Modifier.align(Alignment.CenterHorizontally).padding(bottom = if (alone) 0.dp else BELOW))
                if (!alone) BasicText(text, style = style)
            }
            return@BoxWithConstraints
        }

        val measurer = rememberTextMeasurer()
        val density = LocalDensity.current
        val textWidth = maxWidth - pictureWidth - GAP
        val (beside, below) = remember(text, style, textWidth, pictureWidth, ratio, caption, captionLook, density, measurer) {
            with(density) {
                val laid = measurer.measure(text, style, constraints = Constraints(maxWidth = textWidth.roundToPx()))
                val captionHeight = caption?.let {
                    measurer.measure(it, captionLook, constraints = Constraints(maxWidth = pictureWidth.roundToPx()))
                        .size.height + CAPTION_GAP.toPx()
                } ?: 0f
                splitWrappedText(
                    text, laid.lineCount, laid::getLineTop, { laid.getLineEnd(it) },
                    height = (pictureWidth / ratio + BELOW).toPx() + captionHeight,
                )
            }
        }
        Column {
            Row(horizontalArrangement = Arrangement.spacedBy(GAP)) {
                if (side == BdWrappedImageSide.Start) picture(Modifier)
                BasicText(beside, Modifier.width(textWidth), style = style)
                if (side == BdWrappedImageSide.End) picture(Modifier)
            }
            if (below.isNotEmpty()) BasicText(below, style = style)
        }
    }
}

private val GAP = 24.dp
private val BELOW = 12.dp
private val CAPTION_GAP = 8.dp

/**
 * Where the text parts: the lines that start above [height] go beside the
 * picture, the rest under it.
 */
internal fun splitWrappedText(
    text: String,
    lines: Int,
    top: (Int) -> Float,
    end: (Int) -> Int,
    height: Float,
): Pair<String, String> {
    val (beside, below) = splitWrappedText(AnnotatedString(text), lines, top, end, height)
    return beside.text to below.text
}

/** The same, keeping each part's styles and links. */
internal fun splitWrappedText(
    text: AnnotatedString,
    lines: Int,
    top: (Int) -> Float,
    end: (Int) -> Int,
    height: Float,
): Pair<AnnotatedString, AnnotatedString> {
    val first = (0 until lines).firstOrNull { top(it) >= height } ?: return text to AnnotatedString("")
    val at = if (first == 0) 0 else end(first - 1)
    val besideEnd = text.text.take(at).trimEnd().length
    val belowStart = text.length - text.text.drop(at).trimStart().length
    return text.subSequence(0, besideEnd) to text.subSequence(belowStart, text.length)
}
