// Same Android Gradle Plugin and Kotlin as ARGOS TV, so both projects share the Gradle cache.
plugins {
    id("com.android.application") version "9.1.0" apply false
    id("org.jetbrains.kotlin.plugin.compose") version "2.4.0" apply false
}
