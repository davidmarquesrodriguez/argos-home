package app.argos.home.ui

import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import app.argos.home.data.NowPlayingLook
import app.argos.home.media.NowPlaying
import app.argos.home.media.NowPlayingCenter
import kotlinx.coroutines.delay

private val textShadow = Shadow(Color(0x73000000), blurRadius = 10f)

/**
 * "Lo que suena". Minimal: one line (title · artist) with a bar exactly as wide as the text, and
 * the controls appear above it only while one of them has focus. Card: cover, text, bar and controls.
 */
@Composable
fun NowPlayingWidget(np: NowPlaying, look: NowPlayingLook, modifier: Modifier = Modifier) {
    val progress by produceState(np.progress(), np) {
        while (true) {
            value = np.progress()
            delay(1000)
        }
    }
    when (look) {
        NowPlayingLook.Minimal -> Minimal(np, progress, modifier)
        NowPlayingLook.Card -> Card(np, progress, modifier)
        NowPlayingLook.Hidden -> Unit
    }
}

@Composable
private fun Minimal(np: NowPlaying, progress: Float, modifier: Modifier) {
    val unit = u
    var controlsFocused by remember { mutableStateOf(false) }
    Column(modifier, horizontalAlignment = Alignment.End) {
        Controls(
            playing = np.playing,
            modifier = Modifier.alpha(if (controlsFocused) 1f else 0f),
            onFocusInside = { controlsFocused = it },
        )
        Spacer(Modifier.height(unit * 0.8f))
        // The column is as wide as its widest child (the text), and the bar fills exactly that.
        Column(Modifier.width(IntrinsicSize.Max)) {
            Line(np, Alignment.CenterHorizontally)
            Spacer(Modifier.height(unit * 0.7f))
            Bar(progress, Modifier.fillMaxWidth())
        }
    }
}

@Composable
private fun Card(np: NowPlaying, progress: Float, modifier: Modifier) {
    val unit = u
    val shape = RoundedCornerShape(unit * 1.4f)
    Row(
        modifier
            .width(unit * 34f)
            .clip(shape)
            .background(Color(0x4D000000))
            .border(1.dp, Color(0x1AFFFFFF), shape)
            .padding(start = unit * 0.9f, top = unit * 0.9f, bottom = unit * 0.9f, end = unit * 1.2f),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Cover(np, unit * 4.6f)
        Spacer(Modifier.width(unit * 1.2f))
        Column(Modifier.weight(1f)) {
            Line(np, Alignment.Start)
            Spacer(Modifier.height(unit * 0.7f))
            Bar(progress, Modifier.fillMaxWidth())
            Spacer(Modifier.height(unit * 0.3f))
            Controls(np.playing, Modifier, onFocusInside = {})
        }
    }
}

@Composable
private fun Line(np: NowPlaying, alignment: Alignment.Horizontal) {
    val unit = u
    val style = TextStyle(color = Palette.Ink, fontSize = uSp(1.15f), fontFamily = Sans, shadow = textShadow)
    Row(horizontalArrangement = Arrangement.spacedBy(unit * 0.7f, alignment), verticalAlignment = Alignment.CenterVertically) {
        Equalizer(np.playing)
        BasicText(
            np.title,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            style = style.copy(fontWeight = FontWeight.Medium),
            modifier = Modifier.widthIn(max = unit * 20f),
        )
        np.artist?.takeIf { it.isNotBlank() }?.let {
            BasicText(it, maxLines = 1, overflow = TextOverflow.Ellipsis, style = style, modifier = Modifier.widthIn(max = unit * 12f).alpha(0.6f))
        }
    }
}

@Composable
private fun Bar(progress: Float, modifier: Modifier) {
    val unit = u
    val shape = RoundedCornerShape(50)
    Box(modifier.height(unit * 0.25f).clip(shape).background(Color(0x40FFFFFF))) {
        Box(Modifier.fillMaxHeight().fillMaxWidth(progress).clip(shape).background(Color.White))
    }
}

@Composable
private fun Equalizer(playing: Boolean) {
    val unit = u
    val transition = rememberInfiniteTransition(label = "eq")
    Row(Modifier.height(unit * 0.9f), horizontalArrangement = Arrangement.spacedBy(unit * 0.15f), verticalAlignment = Alignment.Bottom) {
        listOf(0, 400, 700).forEach { offset ->
            val h by transition.animateFloat(
                initialValue = 0.25f,
                targetValue = 1f,
                animationSpec = infiniteRepeatable(tween(500, delayMillis = offset % 500), RepeatMode.Reverse),
                label = "bar",
            )
            Box(
                Modifier
                    .width(unit * 0.22f)
                    .fillMaxHeight(if (playing) h else 0.3f)
                    .clip(RoundedCornerShape(2.dp))
                    .background(Palette.Ink),
            )
        }
    }
}

@Composable
private fun Cover(np: NowPlaying, size: Dp) {
    val shape = RoundedCornerShape(u * 0.8f)
    val art = np.art
    if (art != null) {
        Image(art, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.size(size).clip(shape))
    } else {
        Box(
            Modifier.size(size).clip(shape).background(Brush.linearGradient(listOf(Color(0xFF6B7CFF), Color(0xFF20243A)))),
            contentAlignment = Alignment.Center,
        ) { NoteIcon(Palette.Ink.copy(alpha = 0.85f), Modifier.size(u * 2f)) }
    }
}

@Composable
private fun Controls(playing: Boolean, modifier: Modifier, onFocusInside: (Boolean) -> Unit) {
    val unit = u
    Row(
        modifier.onFocusChanged { onFocusInside(it.hasFocus) },
        horizontalArrangement = Arrangement.spacedBy(unit * 0.3f),
    ) {
        ControlButton(onClick = NowPlayingCenter::previous) { PreviousIcon(it, Modifier.size(unit * 1.4f)) }
        ControlButton(onClick = NowPlayingCenter::togglePlayPause) {
            if (playing) PauseIcon(it, Modifier.size(unit * 1.7f)) else PlayIcon(it, Modifier.size(unit * 1.7f))
        }
        ControlButton(onClick = NowPlayingCenter::next) { NextIcon(it, Modifier.size(unit * 1.4f)) }
    }
}

@Composable
private fun ControlButton(onClick: () -> Unit, icon: @Composable (Color) -> Unit) {
    var focused by remember { mutableStateOf(false) }
    val scale by animateFloatAsState(if (focused) 1.12f else 1f, tween(200), label = "scale")
    Box(
        contentAlignment = Alignment.Center,
        modifier = Modifier
            .size(u * 3.2f)
            .graphicsLayer { scaleX = scale; scaleY = scale }
            .clip(CircleShape)
            .background(if (focused) Palette.GlassHi else Color.Transparent)
            .onFocusChanged { focused = it.isFocused }
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) { onClick() },
    ) { icon(if (focused) Palette.OnGlassHi else Palette.Ink) }
}
