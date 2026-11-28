package app.argos.home.data

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.InputStream
import java.util.UUID

/** A personal photo. [date] is the day it was taken ("2024-08-12"), read by the phone from its EXIF data. */
data class Photo(val id: String, val date: String?, val bytes: Long, val addedAt: Long)

/**
 * Personal photos, kept in the launcher's private storage: the picture (already resized by the
 * phone to 1920 px) and a small square thumbnail for the phone page.
 */
class PhotoStore private constructor(context: Context) {
    private val folder = File(context.filesDir, "photos").apply { mkdirs() }
    private val index = File(folder, "index.json")
    private val lock = Any()
    private val _photos = MutableStateFlow(readIndex())

    /** Newest photo date first. */
    val photos: StateFlow<List<Photo>> = _photos.asStateFlow()

    fun file(id: String): File? = File(folder, "$id.jpg").takeIf { isValidId(id) && it.exists() }

    fun thumb(id: String): File? = File(folder, "$id.thumb.jpg").takeIf { isValidId(id) && it.exists() }

    val freeBytes: Long get() = folder.usableSpace

    /**
     * Saves a JPEG sent by the phone. Returns null when it is not a picture Android can open,
     * so nothing else ever lands in the folder.
     */
    fun add(input: InputStream, length: Long, date: String?): Photo? {
        if (length !in 1..MAX_BYTES) return null
        val id = UUID.randomUUID().toString().replace("-", "")
        val target = File(folder, "$id.jpg")
        val temp = File(folder, "$id.tmp")
        temp.outputStream().use { out -> copyExactly(input, out, length) }

        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(temp.path, bounds)
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) {
            temp.delete()
            return null
        }
        temp.renameTo(target)
        writeThumb(target, File(folder, "$id.thumb.jpg"), bounds.outWidth, bounds.outHeight)

        val photo = Photo(id, date?.takeIf { DATE.matches(it) }, target.length(), System.currentTimeMillis())
        synchronized(lock) {
            _photos.value = sort(_photos.value + photo)
            writeIndex()
        }
        return photo
    }

    fun delete(ids: Collection<String>): Int {
        val wanted = ids.filter(::isValidId).toSet()
        synchronized(lock) {
            val gone = _photos.value.filter { it.id in wanted }
            gone.forEach {
                File(folder, "${it.id}.jpg").delete()
                File(folder, "${it.id}.thumb.jpg").delete()
            }
            _photos.value = _photos.value - gone.toSet()
            writeIndex()
            return gone.size
        }
    }

    /** Decodes a photo for the screen, scaled down to about [maxSide] pixels on its longest side. */
    fun decode(id: String, maxSide: Int): Bitmap? {
        val file = file(id) ?: return null
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(file.path, bounds)
        var sample = 1
        while (maxOf(bounds.outWidth, bounds.outHeight) / (sample * 2) >= maxSide) sample *= 2
        return BitmapFactory.decodeFile(file.path, BitmapFactory.Options().apply { inSampleSize = sample })
    }

    private fun writeThumb(source: File, target: File, width: Int, height: Int) {
        var sample = 1
        while (minOf(width, height) / (sample * 2) >= THUMB) sample *= 2
        val bitmap = BitmapFactory.decodeFile(source.path, BitmapFactory.Options().apply { inSampleSize = sample }) ?: return
        val side = minOf(bitmap.width, bitmap.height)
        val square = Bitmap.createBitmap(bitmap, (bitmap.width - side) / 2, (bitmap.height - side) / 2, side, side)
        val scaled = Bitmap.createScaledBitmap(square, THUMB, THUMB, true)
        target.outputStream().use { scaled.compress(Bitmap.CompressFormat.JPEG, 80, it) }
    }

    private fun readIndex(): List<Photo> = runCatching {
        val array = JSONArray(index.readText())
        sort((0 until array.length()).map { i ->
            val o = array.getJSONObject(i)
            Photo(o.getString("id"), o.optString("date").takeIf { it.isNotBlank() }, o.optLong("bytes"), o.optLong("addedAt"))
        }.filter { File(folder, "${it.id}.jpg").exists() })
    }.getOrDefault(emptyList())

    private fun writeIndex() {
        val array = JSONArray()
        _photos.value.forEach {
            array.put(JSONObject().put("id", it.id).put("date", it.date ?: "").put("bytes", it.bytes).put("addedAt", it.addedAt))
        }
        val temp = File(folder, "index.json.tmp")
        temp.writeText(array.toString())
        temp.renameTo(index)
    }

    private fun sort(list: List<Photo>) = list.sortedWith(compareByDescending<Photo> { it.date ?: "" }.thenByDescending { it.addedAt })

    private fun copyExactly(input: InputStream, out: java.io.OutputStream, length: Long) {
        val buffer = ByteArray(64 * 1024)
        var left = length
        while (left > 0) {
            val read = input.read(buffer, 0, minOf(buffer.size.toLong(), left).toInt())
            if (read < 0) error("La subida se ha cortado")
            out.write(buffer, 0, read)
            left -= read
        }
    }

    companion object {
        /** A 1920 px JPEG is about 0.5 MB; this leaves room for unusual ones and nothing more. */
        const val MAX_BYTES = 12L * 1024 * 1024
        const val MAX_PHOTOS = 500
        private const val THUMB = 240
        private val DATE = Regex("""^\d{4}-\d{2}-\d{2}$""")
        private val ID = Regex("^[0-9a-f]{32}$")

        fun isValidId(id: String) = ID.matches(id)

        @Volatile private var instance: PhotoStore? = null

        fun get(context: Context): PhotoStore =
            instance ?: synchronized(this) { instance ?: PhotoStore(context.applicationContext).also { instance = it } }
    }
}
