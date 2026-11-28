package app.argos.home.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.State
import androidx.compose.runtime.produceState
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private val spanish: Locale = Locale.forLanguageTag("es-ES")

/** The current time, updated just after each minute changes. */
@Composable
fun rememberNow(): State<Long> = produceState(System.currentTimeMillis()) {
    while (true) {
        val now = System.currentTimeMillis()
        value = now
        delay(60_000 - now % 60_000 + 50)
    }
}

fun formatTime(millis: Long): String = SimpleDateFormat("HH:mm", spanish).format(Date(millis))

/** "Viernes, 27 de noviembre". */
fun formatDate(millis: Long): String =
    SimpleDateFormat("EEEE, d 'de' MMMM", spanish).format(Date(millis)).replaceFirstChar { it.titlecase(spanish) }
