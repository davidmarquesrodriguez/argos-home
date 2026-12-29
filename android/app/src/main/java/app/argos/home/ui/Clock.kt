package app.argos.home.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private val spanish: Locale = Locale.forLanguageTag("es-ES")

/** The current time, updated just after each minute changes. */
@Composable
fun rememberNow(): State<Long> {
    val now = remember { mutableLongStateOf(System.currentTimeMillis()) }
    WhileVisible {
        while (true) {
            val millis = System.currentTimeMillis()
            now.longValue = millis
            delay(60_000 - millis % 60_000 + 50)
        }
    }
    return now
}

/**
 * Runs [block] only while the launcher is on screen. A plain LaunchedEffect keeps going behind another
 * app: Compose stops drawing then, but it does not stop the coroutine.
 */
@Composable
fun WhileVisible(vararg keys: Any?, block: suspend CoroutineScope.() -> Unit) {
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(owner, *keys) { owner.repeatOnLifecycle(Lifecycle.State.STARTED, block) }
}

fun formatTime(millis: Long): String = SimpleDateFormat("HH:mm", spanish).format(Date(millis))

/** "Viernes, 27 de noviembre". */
fun formatDate(millis: Long): String =
    SimpleDateFormat("EEEE, d 'de' MMMM", spanish).format(Date(millis)).replaceFirstChar { it.titlecase(spanish) }
