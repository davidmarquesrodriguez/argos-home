package app.argos.home

import android.content.ComponentCallbacks2
import android.content.Intent
import android.os.Bundle
import android.os.SystemClock
import android.provider.Settings
import android.view.KeyEvent
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.compose.ui.platform.ComposeView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import app.argos.home.data.LauncherPrefs
import app.argos.home.data.PhotoStore
import app.argos.home.ui.HomeScreen
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch

/** What bringing the launcher to the front should show. */
enum class HomeRequest { Home, AllApps }

class MainActivity : ComponentActivity() {
    /** Each time the Home button brings the launcher back, the screen returns to its resting state. */
    private val homePressed = MutableSharedFlow<HomeRequest>(extraBufferCapacity = 1, onBufferOverflow = BufferOverflow.DROP_OLDEST)

    /** True while the home screen shows the screensaver. */
    private val saverOn = MutableStateFlow(false)
    private var lastInput = SystemClock.elapsedRealtime()
    private var swallowKey: Int? = null
    private var screenKeptOn = false
    private lateinit var content: ComposeView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        readExtras(intent)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }
        // Reading the list of photos touches the disk: started now, in parallel with the first composition.
        lifecycleScope.launch(Dispatchers.IO) { PhotoStore.get(this@MainActivity) }
        content = ComposeView(this).apply { setContent { HomeScreen(homePressed, saverOn) } }
        setContentView(content)

        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.RESUMED) {
                lastInput = SystemClock.elapsedRealtime()
                while (true) {
                    checkIdle()
                    delay(5_000)
                }
            }
        }
    }

    override fun onStart() {
        super.onStart()
        // On the first start the view is not in the window yet, and it composes by itself when it gets there.
        if (content.isAttachedToWindow && !content.hasComposition) content.createComposition()
    }

    /**
     * Behind another app, and only when Fire OS is about to close apps, the whole screen is let go (photos
     * included) and built again on return. Doing it always would make every Home press slower.
     */
    @Suppress("DEPRECATION")
    override fun onTrimMemory(level: Int) {
        super.onTrimMemory(level)
        val critical = level == ComponentCallbacks2.TRIM_MEMORY_RUNNING_CRITICAL || level >= ComponentCallbacks2.TRIM_MEMORY_MODERATE
        if (critical && !lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED)) content.disposeComposition()
    }

    override fun onPause() {
        super.onPause()
        saverOn.value = false
        keepScreenOn(false)
    }

    /** Touching the window flags makes Android lay the window out again, even when nothing changes: only on a real change. */
    private fun keepScreenOn(on: Boolean) {
        if (on == screenKeptOn) return
        screenKeptOn = on
        if (on) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    /**
     * Fire OS only lets Amazon's Ambient mode be the system screensaver, so the launcher has its own:
     * while it is open it keeps the screen on (Ambient does not appear) and shows the screensaver after
     * the chosen minutes. Once the Fire TV sleep time has passed it lets go, and the Fire Stick sleeps.
     */
    private fun checkIdle() {
        val idle = SystemClock.elapsedRealtime() - lastInput
        val saverAfter = LauncherPrefs.get(this).saverAfter.value.minutes
        if (saverAfter != null && idle >= saverAfter * 60_000L) saverOn.value = true

        val sleepAfter = Settings.Secure.getLong(contentResolver, "sleep_timeout", DEFAULT_SLEEP_MS).takeIf { it > 0 } ?: DEFAULT_SLEEP_MS
        keepScreenOn(idle < sleepAfter)
    }

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        lastInput = SystemClock.elapsedRealtime()
        keepScreenOn(true)
        // Any button just wakes the home screen up; it does not also act on what has focus,
        // so its release is swallowed too.
        if (saverOn.value && event.action == KeyEvent.ACTION_DOWN) {
            saverOn.value = false
            swallowKey = event.keyCode
            return true
        }
        if (swallowKey == event.keyCode) {
            if (event.action == KeyEvent.ACTION_UP) swallowKey = null
            return true
        }
        return super.dispatchKeyEvent(event)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        readExtras(intent)
        lastInput = SystemClock.elapsedRealtime()
        saverOn.value = false
        homePressed.tryEmit(if (intent.getBooleanExtra(EXTRA_OPEN_ALL_APPS, false)) HomeRequest.AllApps else HomeRequest.Home)
    }

    /** The Windows app opens the launcher with the HDMI input the Fire Stick is on (read over HDMI-CEC). */
    private fun readExtras(intent: Intent?) {
        val hdmi = intent?.getIntExtra(EXTRA_FIRE_TV_HDMI, 0) ?: 0
        if (hdmi in 1..9) LauncherPrefs.get(this).fireTvHdmi = hdmi
    }

    private companion object {
        const val EXTRA_FIRE_TV_HDMI = "fire_tv_hdmi"

        /** The performance measurement of the Windows app walks the app list. */
        const val EXTRA_OPEN_ALL_APPS = "open_all_apps"

        /** Fire OS default sleep time (20 minutes) when the setting cannot be read. */
        const val DEFAULT_SLEEP_MS = 20 * 60_000L
    }
}
