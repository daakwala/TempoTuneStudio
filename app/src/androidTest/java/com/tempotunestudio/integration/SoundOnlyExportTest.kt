package com.tempotunestudio.integration

import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.net.Uri
import android.os.SystemClock
import android.provider.MediaStore
import android.view.View
import androidx.core.os.bundleOf
import androidx.core.view.children
import androidx.media3.common.C
import androidx.media3.ui.PlayerView
import androidx.navigation.findNavController
import androidx.test.core.app.ActivityScenario
import androidx.test.espresso.Espresso.onView
import androidx.test.espresso.action.ViewActions.click
import androidx.test.espresso.assertion.ViewAssertions.matches
import androidx.test.espresso.matcher.RootMatchers.isDialog
import androidx.test.espresso.matcher.ViewMatchers.isDisplayed
import androidx.test.espresso.matcher.ViewMatchers.withText
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.google.android.material.chip.ChipGroup
import com.tempotunestudio.MainActivity
import com.tempotunestudio.R
import com.tempotunestudio.export.ExportFormat
import com.tempotunestudio.export.ExportManager
import com.tempotunestudio.processing.ProcessingState
import com.tempotunestudio.processing.VideoProcessor
import com.tempotunestudio.processing.semitonesToPitchFactor
import com.tempotunestudio.ui.editor.Preset
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** Exports from the editor, as a user would, and checks the file that lands in Music. */
@RunWith(AndroidJUnit4::class)
class SoundOnlyExportTest {

    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val tone = File(context.filesDir, "export-test.wav")
    private val video = File(context.filesDir, "export-test.mp4")
    private var scenario: ActivityScenario<MainActivity>? = null
    private var saved: Uri? = null

    @After
    fun cleanUp() {
        scenario?.close()
        saved?.let { context.contentResolver.delete(it, null, null) }
        tone.delete()
        video.delete()
        InstrumentationRegistry.getInstrumentation().runOnMainSync { ExportManager.clear() }
        VideoProcessor(context).clearCache()
    }

    @Test
    fun soundOnlyCanBeChosenForAVideo() {
        writeToneVideo(video)
        open(video)
        chooseSlowed()
        tapExport()
        onView(withText(R.string.export_audio)).inRoot(isDialog()).perform(click())

        val uri = awaitExport()
        assertEquals("audio/mp4", context.contentResolver.getType(uri))
        assertEquals("Music/TempoTuneStudio/", folderOf(uri))
        onView(withText(R.string.export_saved_audio)).inRoot(isDialog()).check(matches(isDisplayed()))
        assertSlowed(uri)
    }

    @Test
    fun anAudioFileIsSavedAsSoundWithTheChosenPitchAndTempo() {
        writeTone(tone, seconds = 10)
        open(tone)
        chooseSlowed()
        tapExport()   // no question, because there is no picture
        assertSlowed(awaitExport())
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private fun chooseSlowed() {
        scenario!!.onActivity { activity ->
            activity.findViewById<ChipGroup>(R.id.preset_chips).children
                .first { it.tag == Preset.SLOWED }.performClick()
        }
    }

    private fun assertSlowed(uri: Uri) {
        val (seconds, frequency) = measure(uri)
        assertEquals(10 / Preset.SLOWED.tempo.toDouble(), seconds, 0.3)
        val expected = 440.0 * semitonesToPitchFactor(Preset.SLOWED.semitones)
        assertEquals(expected, frequency, expected * 0.01)
    }

    private fun open(file: File) {
        scenario = ActivityScenario.launch(MainActivity::class.java).onActivity {
            it.findNavController(R.id.nav_host_fragment)
                .navigate(R.id.editorFragment, bundleOf("videoUri" to Uri.fromFile(file).toString()))
        }
        waitFor("the file to load") {
            var loaded = false
            scenario!!.onActivity {
                val player = it.findViewById<PlayerView>(R.id.player_view)?.player
                loaded = player?.currentTracks?.containsType(C.TRACK_TYPE_AUDIO) == true
            }
            loaded
        }
    }

    private fun tapExport() {
        scenario!!.onActivity { it.findViewById<View>(R.id.btn_export).performClick() }
    }

    private fun awaitExport(): Uri {
        var state: ProcessingState? = null
        waitFor("the export", timeoutMs = 60_000) {
            state = ExportManager.status.value?.state
            state is ProcessingState.Success || state is ProcessingState.Error
        }
        assertTrue("Ended with $state", state is ProcessingState.Success)
        val result = state as ProcessingState.Success
        saved = result.outputUri
        assertEquals(ExportFormat.AUDIO, result.format)
        return result.outputUri
    }

    private fun waitFor(what: String, timeoutMs: Long = 10_000, condition: () -> Boolean) {
        val deadline = SystemClock.uptimeMillis() + timeoutMs
        while (!condition()) {
            if (SystemClock.uptimeMillis() > deadline) throw AssertionError("Timed out waiting for $what")
            SystemClock.sleep(100)
        }
    }

    private fun folderOf(uri: Uri): String? =
        context.contentResolver.query(
            uri, arrayOf(MediaStore.MediaColumns.RELATIVE_PATH), null, null, null
        )!!.use {
            it.moveToFirst()
            it.getString(0)
        }

    /** Decodes the only track and returns its length in seconds and its frequency in hertz. */
    private fun measure(uri: Uri): Pair<Double, Double> {
        val extractor = MediaExtractor()
        extractor.setDataSource(context, uri, null)
        assertEquals("Only sound", 1, extractor.trackCount)
        val format = extractor.getTrackFormat(0)
        extractor.selectTrack(0)
        val rate = format.getInteger(MediaFormat.KEY_SAMPLE_RATE)
        val channels = format.getInteger(MediaFormat.KEY_CHANNEL_COUNT)

        val codec = MediaCodec.createDecoderByType(format.getString(MediaFormat.KEY_MIME)!!)
        codec.configure(format, null, null, 0)
        codec.start()
        val info = MediaCodec.BufferInfo()
        var inputDone = false
        var frames = 0
        var risingCrossings = 0
        var previous: Short = 0
        while (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM == 0) {
            if (!inputDone) {
                val index = codec.dequeueInputBuffer(10_000)
                if (index >= 0) {
                    val size = extractor.readSampleData(codec.getInputBuffer(index)!!, 0)
                    inputDone = size < 0
                    codec.queueInputBuffer(
                        index, 0, size.coerceAtLeast(0), extractor.sampleTime.coerceAtLeast(0),
                        if (inputDone) MediaCodec.BUFFER_FLAG_END_OF_STREAM else 0
                    )
                    extractor.advance()
                }
            }
            val index = codec.dequeueOutputBuffer(info, 10_000)
            if (index >= 0) {
                val samples = codec.getOutputBuffer(index)!!.asShortBuffer()
                for (i in 0 until samples.remaining() step channels) {
                    val sample = samples.get(i)
                    if (previous < 0 && sample >= 0) risingCrossings++
                    previous = sample
                    frames++
                }
                codec.releaseOutputBuffer(index, false)
            }
        }
        codec.release()
        extractor.release()
        val seconds = frames / rate.toDouble()
        return seconds to risingCrossings / seconds
    }
}
