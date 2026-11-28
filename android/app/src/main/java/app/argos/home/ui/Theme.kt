package app.argos.home.ui

import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp

/** Colours of the approved preview: one dark look, white glass, a periwinkle accent. */
object Palette {
    val Ink = Color(0xFFF4F4F5)
    val Glass = Color(0x1FFFFFFF)
    val GlassEdge = Color(0x24FFFFFF)
    val GlassHi = Color(0xF2FFFFFF)
    val OnGlassHi = Color(0xFF111111)
    val Accent = Color(0xFF9FB8FF)
    val Scrim = Color(0xD10A0A0C)
    val Panel = Color(0xE60E0E10)
}

/** Thin, light text like the preview (Roboto Thin / Light on Fire OS). */
val Sans: FontFamily = FontFamily.SansSerif

/**
 * One "u" is 1% of the screen width, the preview's cqw. Everything is sized in u, so the
 * layout looks the same on a 720p, 1080p or 4K Fire Stick.
 */
val LocalUnit = staticCompositionLocalOf { 19.2.dp }

@Composable
fun ScreenUnits(content: @Composable () -> Unit) {
    BoxWithConstraints(Modifier.fillMaxSize()) {
        CompositionLocalProvider(LocalUnit provides maxWidth / 100) { content() }
    }
}

val u: Dp @Composable get() = LocalUnit.current

/** Text size in u. */
@Composable
fun uSp(value: Float): TextUnit = with(LocalDensity.current) { (LocalUnit.current * value).toSp() }

@Composable
fun uDp(value: Float): Dp = LocalUnit.current * value
