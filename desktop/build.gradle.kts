import org.jetbrains.compose.desktop.application.dsl.TargetFormat
import org.jetbrains.kotlin.gradle.dsl.JvmTarget

// A build of its own, so that Compose can use a newer Kotlin than the Android app
plugins {
    kotlin("jvm") version "2.4.21"
    kotlin("plugin.compose") version "2.4.21"
    id("org.jetbrains.compose") version "1.13.0"
}

val composeVersion = "1.13.0"
val javacppVersion = "1.5.14"
val ffmpegVersion = "8.1.2-$javacppVersion"

/** The FFmpeg build for the computer this runs on. The "-gpl" builds must not be used. */
val nativePlatform: String = run {
    val os = System.getProperty("os.name").lowercase()
    val arm = System.getProperty("os.arch") in setOf("aarch64", "arm64")
    when {
        os.startsWith("mac") -> if (arm) "macosx-arm64" else "macosx-x86_64"
        os.startsWith("windows") -> "windows-x86_64"
        else -> if (arm) "linux-arm64" else "linux-x86_64"
    }
}

/** Rules shared with the Android app: compiled from its sources, so there is only one copy. */
val sharedSources by tasks.registering(Sync::class) {
    from("../app/src/main/java") {
        include("com/tempotunestudio/processing/PitchMath.kt")
        include("com/tempotunestudio/ui/editor/EditorFormat.kt")
    }
    into(layout.buildDirectory.dir("shared-sources"))
}

kotlin {
    compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
    sourceSets.main { kotlin.srcDir(sharedSources) }
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

dependencies {
    implementation(compose.desktop.currentOs)
    implementation("org.jetbrains.compose.material3:material3:$composeVersion")

    // FFmpeg, with JavaCPP to call it. Only this computer's build is included.
    listOf("ffmpeg" to ffmpegVersion, "javacpp" to javacppVersion).forEach { (name, version) ->
        implementation("org.bytedeco:$name:$version") { isTransitive = false }
        runtimeOnly("org.bytedeco:$name:$version:$nativePlatform") { isTransitive = false }
    }

    testImplementation(kotlin("test"))
}

tasks.test {
    useJUnitPlatform()
    testLogging {
        events("passed", "failed", "skipped")
        showStandardStreams = true
        exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL
    }
}

compose.desktop {
    application {
        mainClass = "com.tempotunestudio.desktop.MainKt"
        nativeDistributions {
            targetFormats(TargetFormat.Dmg, TargetFormat.Msi)
            packageName = "TempoTuneStudio"
            packageVersion = "1.0.0"
            licenseFile.set(project.file("THIRD_PARTY.md"))
            // Used by JavaCPP and Skia, and not found by the packager on its own
            modules("jdk.unsupported")
        }
    }
}
