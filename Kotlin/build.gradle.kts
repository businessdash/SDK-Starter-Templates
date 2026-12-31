plugins {
    alias(libs.plugins.kotlin.jvm) apply false
    alias(libs.plugins.kotlin.android) apply false
    alias(libs.plugins.kotlin.serialization) apply false
    alias(libs.plugins.compose.compiler) apply false
    alias(libs.plugins.android.application) apply false
    alias(libs.plugins.android.library) apply false
    // [bd:devicestore]
    alias(libs.plugins.ksp) apply false
    // [/bd:devicestore]
}

// So an app that includes this build (`includeBuild`) can ask for a module by
// name: implementation("us.businessdash:bd-forms").
subprojects {
    group = "us.businessdash"
}
