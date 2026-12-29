package app.argos.home.data

import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import android.content.pm.ResolveInfo
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.core.content.ContextCompat
import androidx.core.graphics.drawable.toBitmap
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import java.text.Collator
import java.util.Locale

data class AppEntry(
    val packageName: String,
    val label: String,
    val icon: ImageBitmap?,
    val component: ComponentName,
) {
    fun launchIntent(): Intent = Intent(Intent.ACTION_MAIN)
        .setComponent(component)
        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED)
}

/** Apps the user can open, kept up to date when apps are installed or removed. */
class AppsRepository private constructor(private val context: Context) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val changed = Channel<String>(Channel.UNLIMITED)
    private val _apps = MutableStateFlow<List<AppEntry>?>(null)

    /** Null while the first list is being read. */
    val apps: StateFlow<List<AppEntry>?> = _apps.asStateFlow()

    init {
        val filter = IntentFilter().apply {
            addAction(Intent.ACTION_PACKAGE_ADDED)
            addAction(Intent.ACTION_PACKAGE_REMOVED)
            addAction(Intent.ACTION_PACKAGE_CHANGED)
            addAction(Intent.ACTION_PACKAGE_REPLACED)
            addDataScheme("package")
        }
        // Package broadcasts come from the system; the flag is required from Android 14.
        ContextCompat.registerReceiver(context, object : BroadcastReceiver() {
            override fun onReceive(c: Context, intent: Intent) {
                intent.data?.schemeSpecificPart?.let(changed::trySend)
            }
        }, filter, ContextCompat.RECEIVER_EXPORTED)
        scope.launch {
            // The dock first: reading every icon takes a while and the drawer is not open yet.
            val dock = (LauncherPrefs.get(context).favorites.value ?: LauncherPrefs.DEFAULT_FAVORITES).toSet()
            _apps.value = load { it in dock }
            _apps.value = load()
            for (first in changed) {
                // One update sends several broadcasts in a row: they are read together, and only those apps.
                val dirty = mutableSetOf(first)
                delay(SETTLE_MS)
                while (true) dirty += changed.tryReceive().getOrNull() ?: break
                _apps.value = load(dirty)
            }
        }
    }

    /** Apps already read are kept as they are, except those in [dirty]. */
    private fun load(dirty: Set<String> = emptySet(), withIcon: (String) -> Boolean = { true }): List<AppEntry> {
        val known = _apps.value.orEmpty().associateBy { it.packageName }
        val pm = context.packageManager
        // TV apps first (LEANBACK_LAUNCHER); phone apps only when they are not part of the system.
        val tv = query(pm, Intent.CATEGORY_LEANBACK_LAUNCHER)
        val phone = query(pm, Intent.CATEGORY_LAUNCHER).filter { !it.isSystem() || it.activityInfo.packageName in SYSTEM_SHOWN }
        // A focused icon covers about 4.5 % of the screen width: 86 px at 1080p, where the density is 2.
        val iconSize = (48 * context.resources.displayMetrics.density).toInt().coerceIn(96, 192)

        val collator = Collator.getInstance(Locale.forLanguageTag("es-ES"))
        return (tv + phone)
            .distinctBy { it.activityInfo.packageName }
            .filter { it.activityInfo.packageName != context.packageName && it.activityInfo.packageName !in HIDDEN }
            .map { info ->
                val pkg = info.activityInfo.packageName
                val component = ComponentName(pkg, info.activityInfo.name)
                val old = known[pkg]?.takeIf { pkg !in dirty && it.component == component }
                if (old?.icon != null) return@map old
                AppEntry(
                    packageName = pkg,
                    label = old?.label ?: info.loadLabel(pm).toString().trim(),
                    icon = if (withIcon(pkg)) runCatching { info.loadIcon(pm).toBitmap(iconSize, iconSize).asImageBitmap() }.getOrNull() else null,
                    component = component,
                )
            }
            .sortedWith { a, b -> collator.compare(a.label, b.label) }
    }

    private fun query(pm: PackageManager, category: String): List<ResolveInfo> =
        pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(category), 0)

    private fun ResolveInfo.isSystem() = activityInfo.applicationInfo.flags and ApplicationInfo.FLAG_SYSTEM != 0

    companion object {
        private const val SETTLE_MS = 700L

        /** Amazon system screens that are not apps a person opens from a launcher. */
        private val HIDDEN = setOf(
            "com.amazon.tv.launcher",
            "com.amazon.ftv.profilepicker",
            "com.amazon.audiohome",
            "com.amazon.firetv.troubleshooting",
            "com.amazon.smarthomemapviewapp",
            "com.amazon.spiderpork",
            "com.amazon.whasettings",
            "com.amazon.tv.ftvambient",
            "com.amazon.ftv.screensaver",
            "com.amazon.ssm",
            "com.amazon.hedwig",
            "com.amazon.tahoe",
        )

        /** System apps that only declare the phone launcher category but people do open. */
        private val SYSTEM_SHOWN = setOf("com.amazon.venezia")

        @Volatile private var instance: AppsRepository? = null

        fun get(context: Context): AppsRepository =
            instance ?: synchronized(this) { instance ?: AppsRepository(context.applicationContext).also { instance = it } }
    }
}
