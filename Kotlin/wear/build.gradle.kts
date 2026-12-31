import java.util.Properties

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.compose.compiler)
}

// The Google Play upload key, from keystore.properties or, on a build server,
// PLAY_KEYSTORE_FILE, PLAY_KEYSTORE_PASSWORD, PLAY_KEY_ALIAS and
// PLAY_KEY_PASSWORD. `node scripts/play.mjs key` makes one. Git ignores it.
val uploadKey = Properties().apply {
    rootProject.file("keystore.properties").takeIf { it.exists() }?.inputStream()?.use { load(it) }
}
fun uploadKey(name: String, env: String): String? = System.getenv(env) ?: uploadKey.getProperty(name)
val uploadKeyFile = uploadKey("storeFile", "PLAY_KEYSTORE_FILE")?.let { rootProject.file(it) }?.takeIf { it.exists() }

// The Wear OS app: the customer's alerts and one-tap answers. It signs in with
// a code approved on the phone, then works without the phone nearby.
android {
    namespace = "app.bdstarter.wear"
    compileSdk = 35

    defaultConfig {
        // The same id as the phone app, signed with the same key: that's how
        // Google Play offers the watch app to someone with the phone app.
        applicationId = "app.bdstarter"
        // Wear OS 3.
        minSdk = 30
        // Play asks Wear OS apps for 35 or later, and Wear Compose 1.5 (see
        // libs.versions.toml) builds with SDK 35.
        targetSdk = 35
        // Play takes each number once across the phone and watch apps, so the
        // watch counts from a million.
        versionCode = 1_000_001
        versionName = "0.1.0"
        // [app:ui-tests]
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        // [/app:ui-tests]

        // The keys, from the `local.properties` the whole project shares.
        // ⚠️ PUBLISHABLE TOKEN ONLY: `strings` on an APK finds anything here.
        val properties = Properties().apply {
            val file = rootProject.file("local.properties")
            if (file.exists()) file.inputStream().use { load(it) }
        }
        buildConfigField("String", "BD_HOST", "\"${properties.getProperty("bd.host") ?: "https://businessdash.us"}\"")
        buildConfigField("String", "BD_SITE_ID", "\"${properties.getProperty("bd.siteId") ?: ""}\"")
        buildConfigField("String", "BD_PK", "\"${properties.getProperty("bd.publishableKey") ?: ""}\"")
    }

    signingConfigs {
        if (uploadKeyFile != null) create("upload") {
            storeFile = uploadKeyFile
            storePassword = uploadKey("storePassword", "PLAY_KEYSTORE_PASSWORD")
            keyAlias = uploadKey("keyAlias", "PLAY_KEY_ALIAS")
            keyPassword = uploadKey("keyPassword", "PLAY_KEY_PASSWORD")
        }
    }

    buildTypes {
        release { signingConfig = signingConfigs.findByName("upload") }
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    testOptions {
        unitTests.isIncludeAndroidResources = true
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    jvmToolchain(17)
}

tasks.withType<Test>().configureEach {
    // Robolectric runs Android 15 on Java 21.
    javaLauncher.set(javaToolchains.launcherFor { languageVersion.set(JavaLanguageVersion.of(21)) })
}

dependencies {
    implementation(project(":bd"))
    implementation(project(":bd-brand"))

    implementation(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.wear.compose.material3)
    implementation(libs.wear.compose.foundation)
    implementation(libs.wear.compose.navigation)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.core.splashscreen)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.work.runtime)
    // [app:tile]
    implementation(libs.wear.tiles)
    implementation(libs.wear.protolayout)
    implementation(libs.wear.protolayout.material3)
    implementation(libs.androidx.concurrent.futures.ktx)
    // [/app:tile]
    // [app:complication]
    implementation(libs.wear.complications)
    // [/app:complication]

    testImplementation(libs.junit)
    testImplementation(libs.robolectric)
    testImplementation(platform(libs.compose.bom))
    testImplementation(libs.compose.ui.test.junit4)
    testImplementation(libs.ktor.client.mock)
    debugImplementation(libs.compose.ui.test.manifest)
    // [app:ui-tests]
    // The app on a real watch: ./gradlew :wear:connectedDebugAndroidTest
    androidTestImplementation(platform(libs.compose.bom))
    androidTestImplementation(libs.compose.ui.test.junit4)
    androidTestImplementation(libs.androidx.test.runner)
    // [/app:ui-tests]
}
