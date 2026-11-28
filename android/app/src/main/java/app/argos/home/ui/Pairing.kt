package app.argos.home.ui

import android.graphics.Bitmap
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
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
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import app.argos.home.phone.PhoneServer
import com.google.zxing.BarcodeFormat
import com.google.zxing.EncodeHintType
import com.google.zxing.qrcode.QRCodeWriter
import com.google.zxing.qrcode.decoder.ErrorCorrectionLevel
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * "Configurar desde el móvil": the QR code, the PIN and the address of the phone page. The page
 * is only served while this screen is open.
 */
@Composable
fun PairingScreen(onClose: () -> Unit) {
    val context = LocalContext.current
    val server = remember { PhoneServer(context) }
    val pin by server.pin.collectAsState()
    val address by server.address.collectAsState()
    val connected by server.phoneConnected.collectAsState()
    var started by remember { mutableStateOf(false) }
    var qr by remember { mutableStateOf<ImageBitmap?>(null) }

    DisposableEffect(server) { onDispose { server.stop() } }
    LaunchedEffect(server) {
        withContext(Dispatchers.IO) { server.start() }
        started = true
    }
    LaunchedEffect(address) { qr = address?.let { withContext(Dispatchers.Default) { qrCode(it) } } }

    val close = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { close.requestFocus() } }

    ScreenUnits {
        val unit = u
        Box(Modifier.fillMaxSize().background(Color(0xEB08080A)), contentAlignment = Alignment.Center) {
            Row(Modifier.widthIn(max = unit * 72f), horizontalArrangement = Arrangement.spacedBy(unit * 4.4f), verticalAlignment = Alignment.CenterVertically) {
                Box(
                    Modifier.size(unit * 24f).clip(RoundedCornerShape(unit * 1.6f)).background(Color.White).padding(unit * 1.6f),
                    contentAlignment = Alignment.Center,
                ) {
                    qr?.let { Image(it, null, filterQuality = FilterQuality.None, modifier = Modifier.fillMaxSize()) }
                        ?: BasicText(if (started) "Sin red" else "…", style = TextStyle(color = Color(0xFF111111), fontSize = uSp(1.2f)))
                }
                Column {
                    BasicText("Configura desde el móvil", style = TextStyle(color = Palette.Ink, fontSize = uSp(3f), fontWeight = FontWeight.Light, fontFamily = Sans))
                    Spacer(Modifier.height(unit * 2f))
                    Step(1, "Abre la cámara del móvil y apunta al código.")
                    Step(2, "Escribe este PIN:") {
                        Row(Modifier.padding(top = unit * 0.8f), horizontalArrangement = Arrangement.spacedBy(unit * 0.8f)) {
                            pin.forEach { digit ->
                                Box(Modifier.size(unit * 4.6f, unit * 5.6f).clip(RoundedCornerShape(unit * 1f)).background(Palette.Glass), contentAlignment = Alignment.Center) {
                                    BasicText(digit.toString(), style = TextStyle(color = Palette.Ink, fontSize = uSp(3.4f), fontWeight = FontWeight.Light, fontFamily = Sans))
                                }
                            }
                        }
                    }
                    Step(3, "¿No se abre? Escribe en el navegador del móvil") {
                        BasicText(address ?: "—", style = TextStyle(color = Palette.Ink.copy(alpha = 0.75f), fontSize = uSp(1.2f), fontFamily = FontFamily.Monospace))
                    }
                    Spacer(Modifier.height(unit * 2.4f))
                    Waiting(
                        when {
                            started && address == null -> "La tele no está conectada a ninguna red."
                            connected -> "Móvil conectado. Los cambios que hagas se verán al momento."
                            else -> "Esperando al móvil… El móvil tiene que estar en la misma Wi-Fi."
                        },
                        pulsing = !connected,
                    )
                    Spacer(Modifier.height(unit * 2.4f))
                    CloseButton(Modifier.focusRequester(close), onClose)
                }
            }
        }
    }
}

@Composable
private fun Step(n: Int, text: String, extra: @Composable () -> Unit = {}) {
    val unit = u
    Row(Modifier.padding(bottom = unit * 1.6f), horizontalArrangement = Arrangement.spacedBy(unit * 1.2f)) {
        Box(Modifier.size(unit * 2.6f).clip(CircleShape).background(Palette.Glass), contentAlignment = Alignment.Center) {
            BasicText(n.toString(), style = TextStyle(color = Palette.Ink, fontSize = uSp(1.15f), fontWeight = FontWeight.Medium, fontFamily = Sans))
        }
        Column {
            BasicText(text, style = TextStyle(color = Palette.Ink.copy(alpha = 0.9f), fontSize = uSp(1.35f), fontFamily = Sans))
            extra()
        }
    }
}

@Composable
private fun Waiting(text: String, pulsing: Boolean) {
    val unit = u
    val pulse by rememberInfiniteTransition(label = "wait").animateFloat(0.3f, 1f, infiniteRepeatable(tween(700), RepeatMode.Reverse), label = "dot")
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(unit * 1f)) {
        Box(Modifier.size(unit * 0.9f).alpha(if (pulsing) pulse else 1f).clip(CircleShape).background(if (pulsing) Palette.Accent else Color(0xFF6FD39A)))
        BasicText(text, style = TextStyle(color = Palette.Ink.copy(alpha = 0.8f), fontSize = uSp(1.2f), fontFamily = Sans))
    }
}

@Composable
private fun CloseButton(modifier: Modifier, onClick: () -> Unit) {
    var focused by remember { mutableStateOf(false) }
    val unit = u
    BasicText(
        "Cerrar",
        style = TextStyle(color = if (focused) Palette.OnGlassHi else Palette.Ink, fontSize = uSp(1.2f), fontFamily = Sans),
        modifier = modifier
            .clip(RoundedCornerShape(50))
            .background(if (focused) Palette.GlassHi else Palette.Glass)
            .onFocusChanged { focused = it.isFocused }
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onClick)
            .padding(horizontal = unit * 2f, vertical = unit * 0.9f),
    )
}

/** Black on white, one module per pixel; drawn without smoothing so it stays sharp. */
private fun qrCode(text: String): ImageBitmap {
    val matrix = QRCodeWriter().encode(
        text, BarcodeFormat.QR_CODE, 0, 0,
        mapOf(EncodeHintType.MARGIN to 0, EncodeHintType.ERROR_CORRECTION to ErrorCorrectionLevel.M),
    )
    val bitmap = Bitmap.createBitmap(matrix.width, matrix.height, Bitmap.Config.ARGB_8888)
    for (x in 0 until matrix.width) for (y in 0 until matrix.height) {
        bitmap.setPixel(x, y, if (matrix[x, y]) android.graphics.Color.BLACK else android.graphics.Color.WHITE)
    }
    return bitmap.asImageBitmap()
}
