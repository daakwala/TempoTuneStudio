package com.tempotunestudio.integration

import android.content.pm.ActivityInfo
import android.content.res.Configuration
import android.graphics.Bitmap
import android.net.Uri
import android.os.SystemClock
import android.view.View
import androidx.core.os.bundleOf
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.media3.ui.PlayerView
import androidx.navigation.findNavController
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.tempotunestudio.MainActivity
import com.tempotunestudio.R
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** Opens a wide video in full screen and goes back, on a real screen. */
@RunWith(AndroidJUnit4::class)
class FullScreenTest {

    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val folder = instrumentation.targetContext.filesDir
    private val video = File(folder, "full-screen-test.mp4")
    private val tone = File(folder, "full-screen-test.wav")
    private lateinit var scenario: ActivityScenario<MainActivity>

    @Before
    fun openApp() {
        instrumentation.context.assets.open("tone_video.mp4").use { source ->
            video.outputStream().use { source.copyTo(it) }
        }
        writeTone(tone, seconds = 5)
        // Android explains full screen once, on top of the app
        instrumentation.uiAutomation
            .executeShellCommand("settings put secure immersive_mode_confirmations confirmed").close()
        scenario = ActivityScenario.launch(MainActivity::class.java)
    }

    @After
    fun close() {
        scenario.close()
        video.delete()
        tone.delete()
    }

    @Test
    fun theButtonFillsTheScreenAndRestoresTheEditor() {
        open(video)
        assertEditor()
        press()
        assertFullScreen()
        press()
        assertEditor()
    }

    @Test
    fun backRestoresTheEditorAndKeepsTheVideoOpen() {
        open(video)
        press()
        assertFullScreen()
        onScreen { onBackPressedDispatcher.onBackPressed() }
        assertEditor()
        press()   // the button must know that it was left
        assertFullScreen()
    }

    @Test
    fun aPausedVideoStaysPausedWhereItWas() {
        open(video)
        onScreen { player.pause(); player.seekTo(700) }
        press()
        assertFullScreen()
        waitFor("the video to be loaded again") { player.duration > 0 }
        assertFalse(onScreen { player.playWhenReady })
        assertEquals(700L, onScreen { player.currentPosition })
    }

    @Test
    fun aSongHasNoFullScreen() {
        open(tone)
        waitFor("the button to go") { button.visibility == View.GONE }
        assertEditor()
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private val MainActivity.player get() = findViewById<PlayerView>(R.id.player_view).player!!
    private val MainActivity.button
        get() = findViewById<View>(androidx.media3.ui.R.id.exo_fullscreen)
    private val MainActivity.barsVisible
        get() = ViewCompat.getRootWindowInsets(window.decorView)!!
            .isVisible(WindowInsetsCompat.Type.statusBars())

    private fun open(file: File) {
        scenario.onActivity {
            it.findNavController(R.id.nav_host_fragment)
                .navigate(R.id.editorFragment, bundleOf("videoUri" to Uri.fromFile(file).toString()))
        }
        waitFor("the file to load") { player.duration > 0 }
        if (file == video) waitFor("the picture") { player.videoSize.width > 0 }
    }

    private fun press() = onScreen { button.performClick() }

    private fun assertFullScreen() {
        waitFor("full screen, sideways") {
            val view = findViewById<View>(R.id.player_view)
            resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE &&
                !barsVisible && view.width == window.decorView.width && view.height == window.decorView.height
        }
        onScreen {
            assertFalse(findViewById<View>(R.id.btn_export).isShown)
            assertFalse(findViewById<View>(R.id.slider_pitch).isShown)
            assertFalse(findViewById<View>(R.id.app_bar).isShown)
        }
        // The player covers the video until it has a picture to show
        waitFor("the picture in full screen") {
            findViewById<View>(androidx.media3.ui.R.id.exo_shutter).visibility != View.VISIBLE
        }
        photograph("full")
    }

    private fun assertEditor() {
        waitFor("the editor, upright") {
            resources.configuration.orientation == Configuration.ORIENTATION_PORTRAIT &&
                barsVisible && findViewById<View>(R.id.btn_export).isShown
        }
        onScreen {
            assertTrue(findViewById<View>(R.id.slider_pitch).isShown)
            assertTrue(findViewById<View>(R.id.app_bar).isShown)
            assertEquals(ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED, requestedOrientation)
        }
        photograph("editor")
    }

    /** Kept with the test results, to see what the numbers above cannot tell. */
    private fun photograph(name: String) {
        val target = InstrumentationRegistry.getArguments().getString("additionalTestOutputDir") ?: return
        SystemClock.sleep(700)
        val picture = instrumentation.uiAutomation.takeScreenshot() ?: return
        File(target).mkdirs()
        File(target, "$name.png").outputStream().use { picture.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    private fun <T> onScreen(block: MainActivity.() -> T): T {
        var result: Result<T>? = null
        scenario.onActivity { result = runCatching { it.block() } }
        return result!!.getOrThrow()
    }

    private fun waitFor(what: String, condition: MainActivity.() -> Boolean) {
        val deadline = SystemClock.uptimeMillis() + 15_000
        while (SystemClock.uptimeMillis() < deadline) {
            // The editor opens a moment after the app does
            val met = onScreen { findViewById<PlayerView>(R.id.player_view)?.player != null && condition() }
            if (met) return
            SystemClock.sleep(50)
        }
        throw AssertionError("Timed out waiting for $what")
    }
}
