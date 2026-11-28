package app.argos.home.home

import android.accessibilityservice.AccessibilityService
import android.content.Intent
import android.view.accessibility.AccessibilityEvent
import app.argos.home.MainActivity
import app.argos.home.data.LauncherPrefs
import app.argos.home.ui.AMAZON_HOME

/**
 * Fire OS does not let another app be the home screen, and the Home button cannot be caught.
 * Instead, when the Amazon home window appears, Argos Home is opened on top of it. The user may
 * see the Amazon home for a moment. Only that window change is read: nothing else.
 */
class HomeButtonService : AccessibilityService() {

    override fun onAccessibilityEvent(event: AccessibilityEvent?) {
        if (event?.eventType != AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) return
        if (event.packageName?.toString() != AMAZON_HOME) return
        // Only the home itself; Amazon also shows other screens from the same package.
        if (event.className?.toString()?.contains("HomeActivity") != true) return
        if (System.currentTimeMillis() < LauncherPrefs.get(this).amazonHomeAllowedUntil) return

        startActivity(
            Intent(this, MainActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_REORDER_TO_FRONT or Intent.FLAG_ACTIVITY_NO_ANIMATION),
        )
    }

    override fun onInterrupt() = Unit
}
