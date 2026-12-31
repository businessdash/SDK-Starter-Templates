pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

// Downloads the JDK the modules' `jvmToolchain(17)` asks for when the machine
// doesn't have one, instead of failing with "Cannot find a Java installation".
plugins {
    id("org.gradle.toolchains.foojay-resolver-convention") version "1.0.0"
}

dependencyResolutionManagement {
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "bd-starter"

// The modules, deliberately:
//
//   :bd       — the client. PURE KOTLIN/JVM: no Android dependency, so it
//               builds and tests without the Android SDK, and stays reusable
//               in a server or a Kotlin Multiplatform target later. The forms
//               engine (rules, formulas, controller) lives here too.
//   :bd-forms — the drop-in Compose renderer for BD forms (Android library).
//   :bd-sign-in — native customer sign-in in the business's brand (Android library).
//   :bd-brand — the business's logos, kept on the device and current with the dashboard (Android library).
// [app:phone]
//   :app      — the Android app (Compose) built on them.
// [/app:phone]
// [app:wear]
//   :wear     — the Wear OS app, built on :bd and :bd-brand.
// [/app:wear]
//
// The split means the part most likely to be wrong — decoding, error mapping,
// the access gate — is testable with `./gradlew :bd:test` alone.
include(":bd")
include(":bd-forms")
include(":bd-sign-in")
include(":bd-brand")
// [app:phone]
include(":app")
// [/app:phone]
// [app:wear]
include(":wear")
// [/app:wear]
