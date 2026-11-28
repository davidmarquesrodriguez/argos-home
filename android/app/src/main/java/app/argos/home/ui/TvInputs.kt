package app.argos.home.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandHorizontally
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import app.argos.home.data.TvInput
import app.argos.home.data.VpnState
import kotlinx.coroutines.delay

private val CYAN = Color(0xFF3ADAFD)

/**
 * TV inputs: three dots on the left. Focus only highlights them; OK opens the list. Choosing an
 * input sends it to the Samsung and closes the list; Back or ▶ close it without doing anything.
 */
@Composable
fun InputsRail(fireTvHdmi: Int, onChoose: (TvInput) -> Unit, modifier: Modifier = Modifier) {
    val unit = u
    var open by remember { mutableStateOf(false) }
    var focused by remember { mutableStateOf(false) }
    val dots = remember { FocusRequester() }
    val first = remember { FocusRequester() }
    var returnToDots by remember { mutableStateOf(false) }

    fun close() {
        open = false
        returnToDots = true
    }

    BackHandler(enabled = open) { close() }
    LaunchedEffect(open) {
        if (open) {
            delay(30)
            runCatching { first.requestFocus() }
        }
    }
    LaunchedEffect(returnToDots, open) {
        if (returnToDots && !open) {
            delay(30)
            runCatching { dots.requestFocus() }
            returnToDots = false
        }
    }

    Box(modifier) {
        if (!open) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(
                    verticalArrangement = Arrangement.spacedBy(unit * 0.55f),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    modifier = Modifier
                        .focusRequester(dots)
                        .onFocusChanged { focused = it.isFocused }
                        .clip(RoundedCornerShape(50))
                        .background(if (focused) Palette.GlassHi else Color.Transparent)
                        .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) { open = true }
                        .padding(horizontal = unit * 0.7f, vertical = unit * 0.9f)
                        .alpha(if (focused) 1f else 0.55f),
                ) {
                    repeat(3) {
                        Box(Modifier.size(unit * 0.5f).clip(CircleShape).background(if (focused) Palette.OnGlassHi else Palette.Ink))
                    }
                }
                AnimatedVisibility(focused, enter = fadeIn(tween(150)), exit = fadeOut(tween(100))) {
                    BasicText(
                        "OK · Entradas",
                        style = TextStyle(color = Palette.Ink, fontSize = uSp(1f), fontFamily = Sans),
                        modifier = Modifier
                            .padding(start = unit * 0.8f)
                            .clip(RoundedCornerShape(50))
                            .background(Color(0x99141620))
                            .padding(horizontal = unit * 0.8f, vertical = unit * 0.35f),
                    )
                }
            }
        }

        AnimatedVisibility(open, enter = fadeIn(tween(180)) + expandHorizontally(tween(220)), exit = fadeOut(tween(120))) {
            Column(
                Modifier
                    .width(unit * 21f)
                    .clip(RoundedCornerShape(unit * 1.3f))
                    .background(Color(0xCC14161E))
                    .border(1.dp, Color(0x1FFFFFFF), RoundedCornerShape(unit * 1.3f))
                    .padding(start = unit * 1.1f, end = unit * 1.1f, top = unit * 1.5f, bottom = unit * 1.1f)
                    .onPreviewKeyEvent { e ->
                        if (e.type == KeyEventType.KeyDown && e.key == Key.DirectionRight) { close(); true } else false
                    },
            ) {
                BasicText(
                    "ENTRADA",
                    style = TextStyle(color = Palette.Ink.copy(alpha = 0.6f), fontSize = uSp(1f), fontFamily = Sans, letterSpacing = 0.14.em),
                    modifier = Modifier.padding(start = unit * 0.6f, bottom = unit * 0.8f),
                )
                TvInput.entries.forEachIndexed { index, input ->
                    val hdmi = input.hdmiNumber
                    val isFireTv = hdmi != null && hdmi == fireTvHdmi
                    val (name, tag) = when {
                        isFireTv -> "Fire TV" to "HDMI $hdmi"
                        hdmi != null -> "HDMI $hdmi" to ""
                        input == TvInput.Tv -> "TV" to "antena"
                        else -> "Fuentes de la tele…" to ""
                    }
                    InputRow(
                        name = name,
                        tag = tag,
                        here = isFireTv,
                        icon = { c, m ->
                            when {
                                hdmi != null -> HdmiIcon(c, m)
                                input == TvInput.Tv -> TvIcon(c, m)
                                else -> ListIcon(c, m)
                            }
                        },
                        modifier = if (index == 0) Modifier.focusRequester(first) else Modifier,
                    ) {
                        close()
                        // Choosing the Fire TV while on the Fire TV changes nothing.
                        if (!isFireTv) onChoose(input)
                    }
                }
            }
        }
    }
}

@Composable
private fun InputRow(
    name: String,
    tag: String,
    here: Boolean,
    icon: @Composable (Color, Modifier) -> Unit,
    modifier: Modifier,
    onClick: () -> Unit,
) {
    val unit = u
    var focused by remember { mutableStateOf(false) }
    val ink = if (focused) Palette.OnGlassHi else Palette.Ink
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(unit * 0.9f),
        modifier = modifier
            .fillMaxWidth()
            .onFocusChanged { focused = it.isFocused }
            .clip(RoundedCornerShape(unit * 0.9f))
            .background(if (focused) Palette.GlassHi else Color.Transparent)
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onClick)
            .padding(horizontal = unit * 0.9f, vertical = unit * 0.8f),
    ) {
        icon(ink.copy(alpha = 0.85f), Modifier.size(unit * 1.5f))
        Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
            BasicText(name, style = TextStyle(color = ink, fontSize = uSp(1.25f), fontFamily = Sans))
            if (here) {
                Spacer(Modifier.width(unit * 0.7f))
                Box(Modifier.size(unit * 0.5f).clip(CircleShape).background(CYAN))
            }
        }
        if (tag.isNotEmpty()) BasicText(tag, style = TextStyle(color = ink.copy(alpha = 0.6f), fontSize = uSp(0.9f), fontFamily = Sans))
    }
}

/** While the Samsung shows its "Permitir" message (only the first time). */
@Composable
fun TvPermissionCard(modifier: Modifier = Modifier) {
    val unit = u
    Column(
        horizontalAlignment = Alignment.CenterHorizontally,
        modifier = modifier
            .width(unit * 40f)
            .clip(RoundedCornerShape(unit * 1.4f))
            .background(Color(0xD10F1016))
            .padding(unit * 2.2f),
    ) {
        BasicText("Conectar con la tele", style = TextStyle(color = Palette.Ink, fontSize = uSp(2f), fontFamily = Sans, textAlign = TextAlign.Center))
        Spacer(Modifier.height(unit * 0.8f))
        BasicText(
            "Acepta el aviso que sale ahora en la Samsung con su mando. Solo se pide una vez.",
            style = TextStyle(color = Palette.Ink.copy(alpha = 0.85f), fontSize = uSp(1.25f), fontFamily = Sans, textAlign = TextAlign.Center, lineHeight = uSp(1.8f)),
        )
    }
}

/**
 * VPN on: a small shield next to the settings icon. With focus it says the country the connection
 * comes out of; OK opens the VPN app.
 */
@Composable
fun VpnShield(state: VpnState, onOpen: () -> Unit, modifier: Modifier = Modifier) {
    val unit = u
    var focused by remember { mutableStateOf(false) }
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(unit * 0.6f),
        modifier = modifier
            .height(unit * 3.2f)
            .onFocusChanged { focused = it.isFocused }
            .clip(RoundedCornerShape(50))
            .background(if (focused) Palette.GlassHi else Color.Transparent)
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onOpen)
            .padding(horizontal = if (focused) unit * 1f else unit * 0.8f)
            .alpha(if (focused) 1f else 0.75f),
    ) {
        val ink = if (focused) Palette.OnGlassHi else Palette.Ink
        ShieldIcon(ink, Modifier.size(unit * 1.6f))
        if (focused) {
            BasicText(
                listOfNotNull("VPN", state.country).joinToString(" · "),
                style = TextStyle(color = ink, fontSize = uSp(1.1f), fontFamily = Sans),
            )
        }
    }
}
