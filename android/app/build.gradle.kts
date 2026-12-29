import java.util.Properties

plugins {
    // AGP 9 compiles Kotlin itself; only the Compose compiler plugin is added.
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

// Bump both on every release. The Windows app never installs a lower versionCode over a higher one.
val launcherVersionCode = 6
val launcherVersionName = "0.3.1"

android {
    namespace = "app.argos.home"
    compileSdk = 36

    defaultConfig {
        applicationId = "app.argos.home"
        // Fire OS 6 (Android 7.1) and later.
        minSdk = 25
        targetSdk = 35
        versionCode = launcherVersionCode
        versionName = launcherVersionName
    }

    // Android only installs an update signed with the same key, so releases use a fixed key:
    // android/key.properties (gitignored, see key.properties.example) or ARGOS_HOME_KEYSTORE* variables in CI.
    val keyProps = Properties().apply {
        val f = rootProject.file("key.properties")
        if (f.exists()) f.inputStream().use { load(it) }
    }
    fun key(name: String, env: String): String? = keyProps.getProperty(name) ?: System.getenv(env)
    val storePath = key("storeFile", "ARGOS_HOME_KEYSTORE")

    signingConfigs {
        if (storePath != null) {
            create("release") {
                // Relative paths start at android/, next to key.properties.
                storeFile = rootProject.file(storePath)
                storePassword = key("storePassword", "ARGOS_HOME_KEYSTORE_PASSWORD")
                keyAlias = key("keyAlias", "ARGOS_HOME_KEY_ALIAS")
                keyPassword = key("keyPassword", "ARGOS_HOME_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("release") ?: signingConfigs.getByName("debug")
        }
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2025.12.00")
    implementation(composeBom)
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-graphics")
    implementation("androidx.activity:activity-compose:1.10.1")
    implementation("androidx.core:core-ktx:1.16.0")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.9.1")
    // QR code for "Configurar desde el móvil" (encoder only).
    implementation("com.google.zxing:core:3.5.3")
    debugImplementation("androidx.compose.ui:ui-tooling")
}

// The Windows app embeds the release APK and this file, to know which version it carries.
val writeLauncherInfo by tasks.registering {
    val out = rootProject.file("../windows/src/ArgosHome.Windows/launcher/launcher.json")
    outputs.file(out)
    doLast {
        out.parentFile.mkdirs()
        out.writeText("""{ "versionCode": $launcherVersionCode, "versionName": "$launcherVersionName" }""" + "\n")
    }
}

// Copies the signed release APK next to the Windows app sources: ./gradlew :app:exportToWindows
tasks.register<Copy>("exportToWindows") {
    dependsOn("assembleRelease", writeLauncherInfo)
    from(layout.buildDirectory.file("outputs/apk/release/app-release.apk"))
    into(rootProject.file("../windows/src/ArgosHome.Windows/launcher"))
    rename { "argos-home.apk" }
}
