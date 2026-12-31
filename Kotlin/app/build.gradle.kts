import java.util.Properties

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.compose.compiler)
    // [bd:devicestore]
    alias(libs.plugins.ksp)
    // [/bd:devicestore]
}

// The Google Play upload key, from keystore.properties or, on a build server,
// PLAY_KEYSTORE_FILE, PLAY_KEYSTORE_PASSWORD, PLAY_KEY_ALIAS and
// PLAY_KEY_PASSWORD. `node scripts/play.mjs key` makes one. Git ignores it.
val uploadKey = Properties().apply {
    rootProject.file("keystore.properties").takeIf { it.exists() }?.inputStream()?.use { load(it) }
}
fun uploadKey(name: String, env: String): String? = System.getenv(env) ?: uploadKey.getProperty(name)
val uploadKeyFile = uploadKey("storeFile", "PLAY_KEYSTORE_FILE")?.let { rootProject.file(it) }?.takeIf { it.exists() }

android {
    namespace = "app.bdstarter"
    compileSdk = 36

    defaultConfig {
        applicationId = "app.bdstarter"
        minSdk = 26
        // Google Play's floor for new phone apps and updates since August 31,
        // 2026. Raise it when Play raises it.
        targetSdk = 36
        versionCode = 1
        versionName = "0.1.0"
        // [app:ui-tests]
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        // [/app:ui-tests]

        // Configuration reaches the app through BuildConfig, populated from
        // `local.properties` — there is no .env in an APK, and a value baked
        // into the binary is exactly what an app credential is.
        //
        // ⚠️ PUBLISHABLE TOKEN ONLY. `strings` on an APK finds anything here.
        // `Properties`, imported: inside `android {}` a bare `java.` resolves
        // to the Java extension, not the package, and the script won't compile.
        val properties = Properties().apply {
            val file = rootProject.file("local.properties")
            if (file.exists()) file.inputStream().use { load(it) }
        }

        // The apex host: www redirects to it, and a redirect to another host
        // drops the Authorization header, so every keyed call would fail.
        buildConfigField("String", "BD_HOST", "\"${properties.getProperty("bd.host") ?: "https://businessdash.us"}\"")
        buildConfigField("String", "BD_SITE_ID", "\"${properties.getProperty("bd.siteId") ?: ""}\"")
        buildConfigField("String", "BD_PK", "\"${properties.getProperty("bd.publishableKey") ?: ""}\"")
        // A Live form's slug for the Form tab. Empty: a bundled sample form.
        buildConfigField("String", "BD_FORM", "\"${properties.getProperty("bd.form") ?: ""}\"")
        // A practice quiz's slug for the Quiz tab. Empty: a bundled sample quiz.
        buildConfigField("String", "BD_QUIZ", "\"${properties.getProperty("bd.quiz") ?: ""}\"")
        // The web store's address, for a product's "Copy link". Empty: no link.
        buildConfigField("String", "BD_SITE_URL", "\"${properties.getProperty("bd.siteUrl") ?: ""}\"")
        // The sign-in screen's "Continue with …" buttons: google,apple,discord.
        // Empty: email and password only.
        buildConfigField("String", "BD_OAUTH_PROVIDERS", "\"${properties.getProperty("bd.oauthProviders") ?: ""}\"")
        // Whether plans can be bought from the app: `browser` or `off`.
        buildConfigField("String", "BD_PLAN_CHECKOUT", "\"${properties.getProperty("bd.planCheckout") ?: "off"}\"")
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
        // Robolectric reads the app's manifest and resources.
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
    implementation(project(":bd-forms"))
    implementation(project(":bd-sign-in"))
    implementation(project(":bd-brand"))

    implementation(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.compose.ui.tooling.preview)
    implementation(libs.compose.material3)
    implementation(libs.compose.material.icons.core)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.core.splashscreen)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.coil.compose)
    implementation(libs.coil.network.okhttp)
    // [bd:devicestore]
    // The device store: Room keeps the customer's records and queued submissions on the phone.
    implementation(libs.room.runtime)
    implementation(libs.room.ktx)
    ksp(libs.room.compiler)
    // [/bd:devicestore]

    testImplementation(libs.junit)
    testImplementation(libs.robolectric)
    testImplementation(platform(libs.compose.bom))
    testImplementation(libs.compose.ui.test.junit4)
    testImplementation(libs.ktor.client.mock)
    debugImplementation(libs.compose.ui.test.manifest)
    // [app:ui-tests]
    // The app on a real screen: ./gradlew :app:connectedDebugAndroidTest
    androidTestImplementation(platform(libs.compose.bom))
    androidTestImplementation(libs.compose.ui.test.junit4)
    androidTestImplementation(libs.androidx.test.runner)
    // [/app:ui-tests]
}
