package app.argos.home.backgrounds

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import app.argos.home.ui.WhileVisible
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File

/**
 * The drawn backgrounds are rendered once and kept as JPEG files in the cache, then decoded
 * one at a time, at 1280x720 (3.7 MB each in full colour; RGB_565 showed bands in the skies). They are soft gradients:
 * 720p looks the same on the TV and takes less than half the memory of 1080p.
 */
object BackgroundStore {
    /** Bump when the drawing changes, so old files are redrawn. */
    private const val VERSION = 3
    private val lock = Mutex()

    suspend fun load(context: Context, index: Int): ImageBitmap = withContext(Dispatchers.IO) {
        val file = File(context.cacheDir, "background-v$VERSION-${index.mod(Landscapes.COUNT)}.jpg")
        lock.withLock {
            // Files drawn by an older version are removed the first time.
            context.cacheDir.listFiles { f -> f.name.startsWith("background-v") && !f.name.startsWith("background-v$VERSION-") }?.forEach { it.delete() }
            if (!file.exists()) {
                val bitmap = withContext(Dispatchers.Default) { Landscapes.render(index) }
                val temp = File(file.path + ".tmp")
                temp.outputStream().use { bitmap.compress(Bitmap.CompressFormat.JPEG, 95, it) }
                bitmap.recycle()
                temp.renameTo(file)
            }
        }
        val options = BitmapFactory.Options().apply { inPreferredConfig = Bitmap.Config.ARGB_8888 }
        BitmapFactory.decodeFile(file.path, options).asImageBitmap()
    }
}

/**
 * Full-screen slideshow of the drawn backgrounds: a slow cross-fade between
 * still pictures, stopped while another app is on screen. [startAt] is the first picture shown.
 */
@Composable
fun BackgroundSlideshow(everySeconds: Int, modifier: Modifier = Modifier, startAt: Int = 0) {
    val context = LocalContext.current
    var current by remember { mutableStateOf<ImageBitmap?>(null) }

    var index by remember { mutableIntStateOf(startAt) }
    WhileVisible(everySeconds) {
        while (true) {
            current = BackgroundStore.load(context, index)
            delay(everySeconds * 1000L)
            index++
        }
    }

    Box(modifier.fillMaxSize()) {
        // Only the cross-fade moves. A slow drift looked nice but made the TV redraw 60 times a second
        // without pause (about 30 % of a CPU core at rest), so the pictures stay still between changes.
        Crossfade(targetState = current, animationSpec = tween(1600), label = "background") { image ->
            if (image != null) Image(image, null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
        }
    }
}
