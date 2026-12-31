package app.bd.signin

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

// The "Continue with Apple / Google / Discord" buttons, each drawn to its
// owner's rules for a sign-in button. A brand's button is the brand's, not
// the app's: its colours, logo and wording are not themed.
//
// The rules, the numbers and the artwork come from sdk/brand-buttons in the
// BusinessDash repo (README.md there is the one source); change them there
// first.
//
// Apple   — Human Interface Guidelines, "Sign in with Apple", custom button:
//           black with a white title on a light screen, white with a black
//           title on a dark one. System font, medium, 43% of the height.
//           The logo is Apple's artwork only: see BdAppleLogo.
// Google  — "Sign in with Google" branding guidelines. Light: white fill,
//           #747775 1dp inside stroke, #1F1F1F title. Dark: #131314 fill,
//           #8E918F stroke, #E3E3E3 title. The standard colour "G", never
//           recoloured. Google Sans Medium. At 48dp the button is Google's
//           40dp button scaled 1.2x: G 24dp, title 17sp, spacing 14 / 12 / 14.
// Discord — discord.com/branding. The white symbol, unaltered, on Blurple
//           (#5865F2), beside the word "Discord" so the brand is named.
//
// Every provider button is the same height and width, so Apple's is never
// smaller than another and Google's never less prominent.

/** The height every provider button shares. */
internal val BdProviderButtonHeight: Dp = 48.dp

/** The corner radius the sign-in screen uses for its boxes and buttons. */
internal val BdProviderButtonRadius: Dp = 12.dp

private val ProviderButtonShape = RoundedCornerShape(BdProviderButtonRadius)

/**
 * One "Continue with …" button, in its provider's own look. Providers with
 * no rules of their own get a neutral outlined button of the same height.
 */
@Composable
internal fun BdProviderButton(
    provider: BdOAuthProvider,
    title: String,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    when (provider) {
        BdOAuthProvider.Apple -> AppleButton(title, enabled, onClick)
        BdOAuthProvider.Google -> GoogleButton(title, enabled, onClick)
        BdOAuthProvider.Discord -> DiscordButton(title, enabled, onClick)
        // GitHub and any provider added later: no button rules of their own.
        else -> NeutralButton(title, enabled, onClick)
    }
}

// Apple

@Composable
private fun AppleButton(title: String, enabled: Boolean, onClick: () -> Unit) {
    val dark = isSystemInDarkTheme()
    val ink = if (dark) Color.Black else Color.White
    BrandButton(
        fill = if (dark) Color.White else Color.Black,
        enabled = enabled,
        onClick = onClick,
        padding = PaddingValues(horizontal = 16.dp),
    ) {
        // No gap of our own: Apple's logo file carries its side padding,
        // which sets the distance to the title.
        BdAppleLogo(onDarkFill = !dark, height = BdProviderButtonHeight)
        Text(
            title,
            color = ink,
            // 43% of the button's height: 20.64 at 48, Apple's 21.
            style = TextStyle(fontFamily = FontFamily.Default, fontWeight = FontWeight.Medium, fontSize = 21.sp),
            maxLines = 1,
            softWrap = false,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

/**
 * THE ONE PLACE THE APPLE LOGO COMES FROM. It draws nothing yet, on purpose.
 *
 * Apple allows only its own artwork (Apple Design Resources, the "logo for a
 * button with text" files) on a "Continue with Apple" button. That download
 * needs Apple's licence accepted by the account owner, so the files are not
 * in the repo yet. Never draw an Apple logo by hand and never take one from
 * an icon set: until the artwork is here the button is the title alone.
 *
 * When `sdk/brand-buttons/apple/apple-logo-white.svg` and
 * `apple-logo-black.svg` arrive:
 *  1. Convert each to a vector drawable, unaltered, in this module:
 *     `res/drawable/bd_apple_logo_white.xml` and `bd_apple_logo_black.xml`.
 *  2. Replace this body with
 *     ```
 *     Image(
 *         painterResource(if (onDarkFill) R.drawable.bd_apple_logo_white else R.drawable.bd_apple_logo_black),
 *         contentDescription = null,
 *         modifier = Modifier.height(height),
 *         contentScale = ContentScale.FillHeight,
 *     )
 *     ```
 * Apple's rules for it: the file is as tall as the button, is not cropped,
 * and gets no vertical padding; its built-in side padding is the gap to the
 * title. [onDarkFill] is true on the black button (white logo), false on the
 * white one (black logo).
 */
@Composable
@Suppress("UNUSED_PARAMETER")
private fun BdAppleLogo(onDarkFill: Boolean, height: Dp) {
    // Nothing until Apple's artwork is in the repo. See above.
}

// Google

private val GoogleSansMedium = FontFamily(Font(R.font.google_sans_medium, FontWeight.Medium))

@Composable
private fun GoogleButton(title: String, enabled: Boolean, onClick: () -> Unit) {
    val dark = isSystemInDarkTheme()
    BrandButton(
        fill = if (dark) Color(0xFF131314) else Color.White,
        stroke = if (dark) Color(0xFF8E918F) else Color(0xFF747775),
        enabled = enabled,
        onClick = onClick,
        padding = PaddingValues(horizontal = 14.dp),
    ) {
        // The G on the fill Google ships it on: white, or #131314 at night
        // (drawable-night-*), cut unaltered from Google's own button images.
        Image(painterResource(R.drawable.bd_google_g), contentDescription = null, modifier = Modifier.size(24.dp))
        Spacer(Modifier.width(12.dp))
        Text(
            title,
            color = if (dark) Color(0xFFE3E3E3) else Color(0xFF1F1F1F),
            // Google's 14 / 20, scaled 1.2x with the button.
            style = TextStyle(fontFamily = GoogleSansMedium, fontWeight = FontWeight.Medium, fontSize = 17.sp, lineHeight = 24.sp),
            maxLines = 1,
            softWrap = false,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

// Discord

private val DiscordBlurple = Color(0xFF5865F2)

@Composable
private fun DiscordButton(title: String, enabled: Boolean, onClick: () -> Unit) {
    BrandButton(
        fill = DiscordBlurple,
        enabled = enabled,
        onClick = onClick,
        padding = PaddingValues(horizontal = 16.dp),
    ) {
        // 126.644 x 96 artwork, shown whole and in its own proportions.
        Image(
            painterResource(R.drawable.bd_discord_symbol),
            contentDescription = null,
            modifier = Modifier.size(width = 20.dp * (126.644f / 96f), height = 20.dp),
        )
        Spacer(Modifier.width(12.dp))
        Text(
            title,
            color = Color.White,
            style = TextStyle(fontFamily = FontFamily.Default, fontWeight = FontWeight.SemiBold, fontSize = 17.sp),
            maxLines = 1,
            softWrap = false,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

// The rest

@Composable
private fun NeutralButton(title: String, enabled: Boolean, onClick: () -> Unit) {
    OutlinedButton(
        onClick = onClick,
        enabled = enabled,
        modifier = Modifier.fillMaxWidth().height(BdProviderButtonHeight),
        shape = ProviderButtonShape,
    ) {
        Text(title, style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.onSurface)
    }
}

/**
 * The shape every brand's button shares: full width, 48dp, logo and title
 * centred together. Pressed is 70% opacity and disabled 50%: the brand's
 * colours are never changed to show state, so there is no ripple either.
 */
@Composable
private fun BrandButton(
    fill: Color,
    enabled: Boolean,
    onClick: () -> Unit,
    padding: PaddingValues,
    stroke: Color? = null,
    content: @Composable RowScope.() -> Unit,
) {
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val opacity = if (!enabled) 0.5f else if (pressed) 0.7f else 1f
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .height(BdProviderButtonHeight)
            .graphicsLayer { alpha = opacity }
            .clip(ProviderButtonShape)
            .background(fill)
            .then(if (stroke != null) Modifier.border(BorderStroke(1.dp, stroke), ProviderButtonShape) else Modifier)
            .clickable(
                interactionSource = interaction,
                indication = null,
                enabled = enabled,
                role = Role.Button,
                onClick = onClick,
            )
            .padding(padding),
        horizontalArrangement = Arrangement.Center,
        verticalAlignment = Alignment.CenterVertically,
        content = content,
    )
}
