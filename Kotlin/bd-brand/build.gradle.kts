plugins {
    alias(libs.plugins.android.library)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.compose.compiler)
}

// The business's logos for Compose: `BdLogo(BdLogoKind.App, client)`.
//
// Keeping them and knowing when they've changed is :bd's `BdLogoCache`, plain
// Kotlin tested on the JVM. This module only draws them.
android {
    namespace = "app.bd.brand"
    compileSdk = 36

    defaultConfig {
        minSdk = 26
    }

    buildFeatures {
        compose = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    jvmToolchain(17)
    explicitApi()
}

dependencies {
    api(project(":bd"))

    api(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.compose.foundation)
    // LocalLifecycleOwner, to check again when the app comes to the front.
    implementation(libs.androidx.lifecycle.viewmodel.compose)

    testImplementation(kotlin("test"))
}
