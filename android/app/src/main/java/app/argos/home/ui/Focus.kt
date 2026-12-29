package app.argos.home.ui

import androidx.compose.foundation.focusGroup
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties

private val ARROWS = setOf(FocusDirection.Left, FocusDirection.Right, FocusDirection.Up, FocusDirection.Down)

/**
 * Keeps the arrows of the remote inside an open panel. Without it they reach the home screen's buttons,
 * which are still there behind the panel. Moving focus from code is not affected.
 */
fun Modifier.trapFocus(): Modifier = this
    .focusProperties { onExit = { if (requestedFocusDirection in ARROWS) cancelFocusChange() } }
    .focusGroup()

/**
 * Focuses the target as soon as it is on screen, usually on the next frame. Items of a lazy grid do not
 * exist until the grid has been measured, so the first try may be too early.
 */
suspend fun FocusRequester.requestWhenReady() {
    repeat(10) {
        withFrameNanos {}
        if (runCatching { requestFocus(FocusDirection.Enter) }.getOrDefault(false)) return
    }
}
