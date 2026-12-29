package app.argos.home.ui

import android.graphics.Bitmap
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.ColorMatrix
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import app.argos.home.data.Photo
import app.argos.home.data.PhotoStore
import app.argos.home.data.PhotoStyle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlin.random.Random

private val months = listOf("enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre")

/** "12 de agosto de 2024", as written on the polaroid. */
fun polaroidDate(iso: String?): String {
    val parts = iso?.split('-')?.mapNotNull { it.toIntOrNull() } ?: return ""
    if (parts.size != 3 || parts[1] !in 1..12) return ""
    return "${parts[2]} de ${months[parts[1] - 1]} de ${parts[0]}"
}

/** The blurred background: brightness 0.55 and saturation 1.15, like the preview. */
private val dimmed = ColorFilter.colorMatrix(
    ColorMatrix().apply {
        setToSaturation(1.15f)
        timesAssign(ColorMatrix().apply { setToScale(.55f, .55f, .55f, 1f) })
    },
)

/** Three passes of a box blur (close to a Gaussian), horizontally and vertically, on a small bitmap. */
private fun blur(source: Bitmap, radius: Int): Bitmap {
    val w = source.width
    val h = source.height
    var pixels = IntArray(w * h).also { source.getPixels(it, 0, w, 0, 0, w, h) }
    var temp = IntArray(w * h)
    repeat(3) {
        boxPass(pixels, temp, w, h, radius, horizontal = true)
        boxPass(temp, pixels, w, h, radius, horizontal = false)
    }
    return Bitmap.createBitmap(pixels, w, h, Bitmap.Config.ARGB_8888)
}

private fun boxPass(src: IntArray, dst: IntArray, w: Int, h: Int, r: Int, horizontal: Boolean) {
    val lines = if (horizontal) h else w
    val length = if (horizontal) w else h
    val window = 2 * r + 1
    for (line in 0 until lines) {
        fun at(i: Int): Int {
            val c = i.coerceIn(0, length - 1)
            return src[if (horizontal) line * w + c else c * w + line]
        }
        var red = 0; var green = 0; var blue = 0
        for (i in -r..r) {
            val p = at(i)
            red += (p shr 16) and 0xFF; green += (p shr 8) and 0xFF; blue += p and 0xFF
        }
        for (i in 0 until length) {
            dst[if (horizontal) line * w + i else i * w + line] = (0xFF shl 24) or ((red / window) shl 16) or ((green / window) shl 8) or (blue / window)
            val add = at(i + r + 1)
            val remove = at(i - r)
            red += ((add shr 16) and 0xFF) - ((remove shr 16) and 0xFF)
            green += ((add shr 8) and 0xFF) - ((remove shr 8) and 0xFF)
            blue += (add and 0xFF) - (remove and 0xFF)
        }
    }
}

private class Dropped(val id: Long, val image: ImageBitmap, val caption: String, val rotation: Float, val x: Float, val y: Float)

/**
 * Personal photos as the background. Polaroids: every few seconds a new one falls on a pile of at
 * most four, over the same photo blurred. Full screen: the photos cross-fade with a slow drift.
 */
@Composable
fun PhotoBackdrop(photos: List<Photo>, style: PhotoStyle, everySeconds: Int, showDate: Boolean, saver: Boolean, covered: Boolean) {
    val context = LocalContext.current
    val store = remember { PhotoStore.get(context) }
    var index by remember { mutableStateOf(0) }
    // Photos change while the screen is up (the phone adds or deletes them): keep cycling over the current list.
    val current = photos[index % photos.size]

    WhileVisible(photos.size, everySeconds) {
        while (true) {
            delay(everySeconds * 1000L)
            index++
        }
    }

    when (style) {
        PhotoStyle.Full -> FullScreenPhoto(current, store)
        PhotoStyle.Polaroid -> PolaroidPile(current, store, showDate, saver, covered)
    }
}

@Composable
private fun FullScreenPhoto(photo: Photo, store: PhotoStore) {
    var image by remember { mutableStateOf<ImageBitmap?>(null) }
    LaunchedEffect(photo.id) {
        image = withContext(Dispatchers.IO) { store.decode(photo.id, 1920)?.asImageBitmap() } ?: image
    }
    // Still pictures with a cross-fade: a continuous drift kept the TV redrawing 60 times a second.
    Crossfade(targetState = image, animationSpec = tween(1600), label = "photo") { bitmap ->
        if (bitmap != null) Image(bitmap, null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
    }
}

@Composable
private fun PolaroidPile(photo: Photo, store: PhotoStore, showDate: Boolean, saver: Boolean, covered: Boolean) {
    val pile = remember { mutableStateListOf<Dropped>() }
    var blurred by remember { mutableStateOf<ImageBitmap?>(null) }

    LaunchedEffect(photo.id) {
        val (card, background) = withContext(Dispatchers.IO) {
            val bitmap = store.decode(photo.id, 900) ?: return@withContext null to null
            val side = minOf(bitmap.width, bitmap.height)
            val square = Bitmap.createBitmap(bitmap, (bitmap.width - side) / 2, (bitmap.height - side) / 2, side, side)
            val card = Bitmap.createScaledBitmap(square, 640, 640, true)
            // RenderEffect blur needs Android 12; Fire OS 8 is Android 11. A small copy, blurred in software
            // and drawn full screen with smoothing, gives the same soft background.
            val small = Bitmap.createScaledBitmap(bitmap, 160, (160f * bitmap.height / bitmap.width).toInt().coerceAtLeast(1), true)
            card.asImageBitmap() to blur(small, radius = 6).asImageBitmap()
        }
        if (card == null) return@LaunchedEffect
        blurred = background
        val random = Random(photo.id.hashCode())
        pile += Dropped(System.nanoTime(), card, polaroidDate(photo.date), random.nextFloat() * 14 - 7, random.nextFloat() * 14 - 7, random.nextFloat() * 8 - 4)
        while (pile.size > 4) pile.removeAt(0)
    }

    Box(Modifier.fillMaxSize()) {
        Crossfade(targetState = blurred, animationSpec = tween(1600), label = "blur") { bg ->
            if (bg != null) {
                Image(
                    bg, null, contentScale = ContentScale.Crop, filterQuality = FilterQuality.High,
                    colorFilter = dimmed,
                    modifier = Modifier.fillMaxSize().graphicsLayer { scaleX = 1.15f; scaleY = 1.15f },
                )
            }
        }

        // In the screensaver the pile moves towards the centre and grows a little.
        val shift by animateFloatAsState(if (saver) 1f else 0f, tween(900, easing = CubicBezierEasing(.2f, .8f, .2f, 1f)), label = "pile")
        val unit = u
        Box(
            Modifier
                .align(Alignment.TopEnd)
                .padding(top = unit * 9f, end = unit * 7f)
                .size(unit * 40f, unit * 36f)
                .graphicsLayer {
                    // Behind a full-screen panel only the blurred background is drawn.
                    alpha = if (covered) 0f else 1f
                    translationX = -shift * (unit * 23f).toPx()
                    translationY = shift * (unit * 1f).toPx()
                    val s = 1f + 0.25f * shift
                    scaleX = s; scaleY = s
                },
        ) {
            pile.forEach { dropped ->
                key(dropped.id) { Polaroid(dropped, showDate, Modifier.align(Alignment.Center)) }
            }
        }
    }
}

@Composable
private fun Polaroid(p: Dropped, showDate: Boolean, modifier: Modifier) {
    val unit = u
    val fall = remember { Animatable(0f) }
    LaunchedEffect(Unit) { fall.animateTo(1f, tween(1000, easing = CubicBezierEasing(.2f, .8f, .2f, 1f))) }
    Column(
        modifier
            .offset(x = unit * p.x, y = unit * p.y)
            .graphicsLayer {
                val t = fall.value
                alpha = t
                rotationZ = p.rotation + 9f * (1 - t)
                translationY = -(unit * 7f).toPx() * (1 - t)
                val s = 1f + 0.14f * (1 - t)
                scaleX = s; scaleY = s
            }
            .width(unit * 21f)
            .shadow(unit * 1.4f, RoundedCornerShape(unit * 0.25f))
            .background(Color(0xFFFBFAF6), RoundedCornerShape(unit * 0.25f))
            .padding(start = unit * 1f, end = unit * 1f, top = unit * 1f),
    ) {
        Image(p.image, null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxWidth().aspectRatio(1f).clip(RoundedCornerShape(unit * 0.1f)))
        Box(Modifier.fillMaxWidth().height(unit * 4.4f), contentAlignment = Alignment.Center) {
            if (showDate && p.caption.isNotEmpty()) {
                BasicText(
                    p.caption,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    // Handwriting: Android's "cursive" family.
                    style = TextStyle(color = Color(0xFF2B2B2B), fontSize = uSp(2.1f), fontFamily = FontFamily.Cursive, textAlign = TextAlign.Center),
                )
            }
        }
    }
}
