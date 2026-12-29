package app.argos.home.media

import android.content.ComponentName
import android.graphics.Bitmap
import android.media.MediaMetadata
import android.media.session.MediaController
import android.media.session.MediaSessionManager
import android.media.session.PlaybackState
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.service.notification.NotificationListenerService
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.core.graphics.scale
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

data class NowPlaying(
    val title: String,
    val artist: String?,
    val durationMs: Long,
    private val positionMs: Long,
    private val positionAt: Long,
    private val speed: Float,
    val playing: Boolean,
    val art: ImageBitmap?,
) {
    /** Where the song is now: the session reports a position and the time it was taken. */
    fun progress(now: Long = SystemClock.elapsedRealtime()): Float {
        if (durationMs <= 0) return 0f
        val position = if (playing) positionMs + ((now - positionAt) * speed).toLong() else positionMs
        return (position.toFloat() / durationMs).coerceIn(0f, 1f)
    }
}

/** What is playing in any app (Spotify, YouTube Music…), shared by the home screen and the screensaver. */
object NowPlayingCenter {
    private val _state = MutableStateFlow<NowPlaying?>(null)
    val state: StateFlow<NowPlaying?> = _state.asStateFlow()

    /** False until the user grants notification access (the Windows app does it). */
    val available = MutableStateFlow(false)

    internal var controller: MediaController? = null

    internal fun publish(value: NowPlaying?) {
        _state.value = value
    }

    fun togglePlayPause() {
        val c = controller ?: return
        if (c.playbackState?.state == PlaybackState.STATE_PLAYING) c.transportControls.pause() else c.transportControls.play()
    }

    fun next() {
        controller?.transportControls?.skipToNext()
    }

    fun previous() {
        controller?.transportControls?.skipToPrevious()
    }
}

/**
 * Android only shares the list of media sessions with an enabled notification listener.
 * Notifications themselves are ignored.
 */
class MediaListenerService : NotificationListenerService() {
    private val main = Handler(Looper.getMainLooper())
    private var sessions: MediaSessionManager? = null
    private var watched: MediaController? = null

    // Kept between playback changes: asking for the metadata again copies the cover from the other app.
    private var metadata: MediaMetadata? = null
    private var cover: ImageBitmap? = null

    private val sessionsChanged = MediaSessionManager.OnActiveSessionsChangedListener { list -> choose(list.orEmpty()) }

    private val callback = object : MediaController.Callback() {
        override fun onMetadataChanged(metadata: MediaMetadata?) {
            read(metadata)
            publish()
        }
        override fun onPlaybackStateChanged(state: PlaybackState?) = publish()
        override fun onSessionDestroyed() = choose(sessions?.getActiveSessions(component()).orEmpty())
    }

    override fun onListenerConnected() {
        val manager = getSystemService(MediaSessionManager::class.java) ?: return
        sessions = manager
        NowPlayingCenter.available.value = true
        manager.addOnActiveSessionsChangedListener(sessionsChanged, component(), main)
        choose(manager.getActiveSessions(component()))
    }

    override fun onListenerDisconnected() {
        sessions?.removeOnActiveSessionsChangedListener(sessionsChanged)
        watch(null)
        NowPlayingCenter.available.value = false
    }

    private fun component() = ComponentName(this, MediaListenerService::class.java)

    /** The session that is playing wins; otherwise one that is paused with a song loaded. */
    private fun choose(list: List<MediaController>) {
        val playing = list.firstOrNull { it.playbackState?.state == PlaybackState.STATE_PLAYING }
        val paused = list.firstOrNull { it.metadata?.getString(MediaMetadata.METADATA_KEY_TITLE) != null && it.playbackState?.state in ACTIVE }
        watch(playing ?: paused)
    }

    private fun watch(controller: MediaController?) {
        if (watched?.sessionToken == controller?.sessionToken) {
            read(watched?.metadata)
            publish()
            return
        }
        watched?.unregisterCallback(callback)
        watched = controller
        controller?.registerCallback(callback, main)
        NowPlayingCenter.controller = controller
        read(controller?.metadata)
        publish()
    }

    private fun read(value: MediaMetadata?) {
        metadata = value
        cover = value?.let(::art)
    }

    private fun publish() {
        val c = watched
        val metadata = metadata
        val state = c?.playbackState
        val title = metadata?.getString(MediaMetadata.METADATA_KEY_TITLE)
        if (c == null || title.isNullOrBlank() || state == null || state.state !in ACTIVE) {
            NowPlayingCenter.publish(null)
            return
        }
        NowPlayingCenter.publish(
            NowPlaying(
                title = title,
                artist = metadata.getString(MediaMetadata.METADATA_KEY_ARTIST) ?: metadata.getString(MediaMetadata.METADATA_KEY_ALBUM_ARTIST),
                durationMs = metadata.getLong(MediaMetadata.METADATA_KEY_DURATION),
                positionMs = state.position,
                positionAt = state.lastPositionUpdateTime.takeIf { it > 0 } ?: SystemClock.elapsedRealtime(),
                speed = state.playbackSpeed.takeIf { it > 0f } ?: 1f,
                playing = state.state == PlaybackState.STATE_PLAYING,
                art = cover,
            ),
        )
    }

    private fun art(metadata: MediaMetadata): ImageBitmap? {
        val bitmap: Bitmap = metadata.getBitmap(MediaMetadata.METADATA_KEY_ART)
            ?: metadata.getBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART)
            ?: return null
        val side = 192
        return runCatching { (if (bitmap.width > side) bitmap.scale(side, side) else bitmap).asImageBitmap() }.getOrNull()
    }

    private companion object {
        val ACTIVE = setOf(PlaybackState.STATE_PLAYING, PlaybackState.STATE_PAUSED, PlaybackState.STATE_BUFFERING)
    }
}
