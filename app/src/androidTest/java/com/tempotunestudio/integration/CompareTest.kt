package com.tempotunestudio.integration

import android.net.Uri
import android.os.SystemClock
import android.view.MotionEvent
import android.view.View
import android.widget.TextView
import androidx.core.os.bundleOf
import androidx.core.view.children
import androidx.core.view.isVisible
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.ui.PlayerView
import androidx.navigation.findNavController
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.tempotunestudio.MainActivity
import com.tempotunestudio.R
import com.tempotunestudio.processing.semitonesToPitchFactor
import com.tempotunestudio.ui.editor.Preset
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.sin

/** Drives the presets and the compare button against a real player. */
@RunWith(AndroidJUnit4::class)
class CompareTest {

    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val tone = File(context.filesDir, "compare-test.wav")
    private lateinit var scenario: ActivityScenario<MainActivity>

    private val slowed =
        PlaybackParameters(Preset.SLOWED.tempo, semitonesToPitchFactor(Preset.SLOWED.semitones))

    @Before
    fun openEditor() {
        writeTone(tone, seconds = 20)
        scenario = ActivityScenario.launch(MainActivity::class.java)
        scenario.onActivity {
            it.findNavController(R.id.nav_host_fragment)
                .navigate(R.id.editorFragment, bundleOf("videoUri" to Uri.fromFile(tone).toString()))
        }
        waitFor("the tone to play") { player.isPlaying }
    }

    @After
    fun close() {
        scenario.close()
        tone.delete()
    }

    @Test
    fun presetReachesThePlayerAndIsMarked() {
        assertFalse("Nothing to compare yet", onScreen { compare.isVisible })
        choose(Preset.SLOWED)
        assertEquals(slowed, onScreen { player.playbackParameters })
        assertEquals(listOf(Preset.SLOWED), marked())
        assertTrue(onScreen { compare.isVisible })

        choose(Preset.SLOWED)
        assertEquals("A second tap keeps the mark", listOf(Preset.SLOWED), marked())

        onScreen { findViewById<View>(R.id.btn_tempo_up).performClick() }
        waitFor("the mark to go") { marked(this).isEmpty() }

        choose(Preset.ORIGINAL)
        assertFalse(onScreen { compare.isVisible })
    }

    @Test
    fun holdingPlaysTheOriginalFromTheSameSpot() {
        choose(Preset.SLOWED)
        val before = onScreen { player.currentPosition }
        touch(MotionEvent.ACTION_DOWN)
        assertEquals(PlaybackParameters.DEFAULT, onScreen { player.playbackParameters })
        assertEquals(context.getString(R.string.compare_playing), onScreen { compare.text.toString() })
        SystemClock.sleep(1500)
        val after = onScreen { player.currentPosition }
        assertTrue("Moved from $before to $after ms", after - before in 500..4000)

        touch(MotionEvent.ACTION_UP)
        assertEquals(slowed, onScreen { player.playbackParameters })
        assertTrue(onScreen { player.playWhenReady })
        assertTrue("No jump back", onScreen { player.currentPosition } >= after)
    }

    @Test
    fun holdingAPausedVideoPlaysItOnlyMeanwhile() {
        choose(Preset.SLOWED)
        onScreen { player.pause() }
        touch(MotionEvent.ACTION_DOWN)
        waitFor("playback while held") { player.isPlaying }
        touch(MotionEvent.ACTION_CANCEL)
        assertFalse(onScreen { player.playWhenReady })
    }

    @Test
    fun holdingAtTheEndStartsAgain() {
        choose(Preset.SLOWED)
        onScreen { player.seekTo(player.duration) }
        waitFor("the end") { player.playbackState == Player.STATE_ENDED }
        touch(MotionEvent.ACTION_DOWN)
        waitFor("playback from the start") { player.isPlaying && player.currentPosition < 5000 }
        touch(MotionEvent.ACTION_UP)
    }

    @Test
    fun recreatingTheScreenWhileHoldingEndsTheComparison() {
        choose(Preset.SLOWED)
        onScreen { player.pause() }
        touch(MotionEvent.ACTION_DOWN)
        scenario.recreate()
        waitFor("the preset to return") { player.playbackParameters == slowed }
        assertFalse("Still paused", onScreen { player.playWhenReady })
        assertEquals(listOf(Preset.SLOWED), marked())
        assertEquals(context.getString(R.string.compare_hold), onScreen { compare.text.toString() })
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private val MainActivity.player get() = findViewById<PlayerView>(R.id.player_view).player!!
    private val MainActivity.compare get() = findViewById<TextView>(R.id.btn_compare)
    private val MainActivity.chips
        get() = findViewById<ChipGroup>(R.id.preset_chips).children.map { it as Chip }

    private fun marked(activity: MainActivity) =
        activity.chips.filter { it.isChecked }.map { it.tag as Preset }.toList()

    private fun marked() = onScreen { marked(this) }

    private fun choose(preset: Preset) {
        onScreen { chips.first { it.tag == preset }.performClick() }
        waitFor("$preset") {
            abs(player.playbackParameters.speed - preset.tempo) < 0.001f &&
                compare.isVisible == (preset != Preset.ORIGINAL)
        }
    }

    private fun touch(action: Int) = onScreen {
        val now = SystemClock.uptimeMillis()
        val event = MotionEvent.obtain(now, now, action, 5f, 5f, 0)
        compare.dispatchTouchEvent(event)
        event.recycle()
    }

    private fun <T> onScreen(block: MainActivity.() -> T): T {
        var result: Result<T>? = null
        scenario.onActivity { result = runCatching { it.block() } }
        return result!!.getOrThrow()
    }

    private fun waitFor(what: String, condition: MainActivity.() -> Boolean) {
        val deadline = SystemClock.uptimeMillis() + 10_000
        while (SystemClock.uptimeMillis() < deadline) {
            // The editor opens a moment after the app does
            val met = onScreen { findViewById<PlayerView>(R.id.player_view)?.player != null && condition() }
            if (met) return
            SystemClock.sleep(50)
        }
        throw AssertionError("Timed out waiting for $what")
    }

    /** A 440 Hz tone as 16-bit mono WAV, so the test needs no download. */
    private fun writeTone(file: File, seconds: Int) {
        val rate = 44_100
        val dataSize = rate * seconds * 2
        val wav = ByteBuffer.allocate(44 + dataSize).order(ByteOrder.LITTLE_ENDIAN)
        wav.put("RIFF".toByteArray()).putInt(36 + dataSize).put("WAVEfmt ".toByteArray())
        wav.putInt(16).putShort(1).putShort(1).putInt(rate).putInt(rate * 2)
        wav.putShort(2).putShort(16).put("data".toByteArray()).putInt(dataSize)
        repeat(rate * seconds) { i ->
            wav.putShort((sin(2 * PI * 440 * i / rate) * 8000).toInt().toShort())
        }
        file.writeBytes(wav.array())
    }
}
