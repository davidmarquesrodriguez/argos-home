package app.argos.home.ui

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.requiredWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.argos.home.data.AppEntry

enum class LabelMode { OnFocus, Always }

/**
 * A square of white glass with the app's icon. When it has focus it turns solid white, grows
 * and rises a little; in the dock the name only appears then.
 */
@Composable
fun AppTile(
    label: String,
    labelMode: LabelMode,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    tileModifier: Modifier = Modifier,
    editing: Boolean = false,
    favorite: Boolean = false,
    icon: @Composable (onHighlight: Boolean) -> Unit,
) {
    var focused by remember { mutableStateOf(false) }
    val highlight = focused || editing
    val scale by animateFloatAsState(if (highlight) 1.12f else 1f, tween(220), label = "scale")
    val lift by animateFloatAsState(if (highlight) 1f else 0f, tween(220), label = "lift")
    val unit = u
    val shape = RoundedCornerShape(unit * 1.6f)

    // The column is exactly as wide as the tile; the label below may overflow it, centred.
    Column(modifier.width(unit * 6.4f), horizontalAlignment = Alignment.CenterHorizontally) {
        Box(
            contentAlignment = Alignment.Center,
            modifier = tileModifier
                .size(unit * 6.4f)
                .graphicsLayer {
                    scaleX = scale
                    scaleY = scale
                    translationY = -lift * (unit * 0.6f).toPx()
                }
                .clip(shape)
                .background(if (highlight) Palette.GlassHi else Palette.Glass)
                .border(if (editing) unit * 0.2f else 1.dp, if (editing) Palette.Accent else Palette.GlassEdge, shape)
                .onFocusChanged { focused = it.isFocused }
                .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onClick),
        ) {
            icon(highlight)
            if (favorite) {
                // The drawer marks the favourites with a small bar under the icon.
                Box(
                    Modifier
                        .align(Alignment.BottomCenter)
                        .graphicsLayer { translationY = -(unit * 0.7f).toPx() }
                        .size(unit * 1.6f, unit * 0.25f)
                        .clip(RoundedCornerShape(50))
                        .background((if (highlight) Palette.OnGlassHi else Palette.Ink).copy(alpha = 0.5f)),
                )
            }
        }
        Spacer(Modifier.height(unit * 0.8f))
        val visible = labelMode == LabelMode.Always || focused || editing
        BasicText(
            text = label,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            style = TextStyle(color = Palette.Ink, fontSize = uSp(1.05f), fontFamily = Sans, textAlign = TextAlign.Center),
            // Wider than the tile, centred under it, so a long name never pushes the other icons.
            modifier = Modifier
                .requiredWidth(unit * (if (labelMode == LabelMode.Always) 10f else 18f))
                .alpha(if (!visible) 0f else if (labelMode == LabelMode.Always && !focused) 0.75f else 1f),
        )
    }
}

/** The app's own icon, or its initials when it has none. */
@Composable
fun AppIcon(app: AppEntry, highlight: Boolean) {
    val unit = u
    val icon = app.icon
    if (icon != null) {
        Image(bitmap = icon, contentDescription = null, modifier = Modifier.size(unit * 4f).clip(RoundedCornerShape(unit * 0.8f)))
    } else {
        BasicText(
            text = initials(app.label),
            style = TextStyle(
                color = if (highlight) Palette.OnGlassHi else Palette.Ink,
                fontSize = uSp(1.9f),
                fontWeight = FontWeight.Medium,
                fontFamily = Sans,
            ),
        )
    }
}

private fun initials(name: String) = name
    .replace(Regex("[^\\p{L}\\p{N} +]"), "")
    .split(' ')
    .filter { it.isNotBlank() }
    .take(2)
    .joinToString("") { it.first().uppercase() }

@Composable
fun AllAppsIcon(highlight: Boolean) {
    DotsIcon(if (highlight) Palette.OnGlassHi else Palette.Ink, Modifier.size(u * 2f))
}

