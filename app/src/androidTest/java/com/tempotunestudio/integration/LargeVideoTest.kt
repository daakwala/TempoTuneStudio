package com.tempotunestudio.integration

import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.MediaMuxer
import android.net.Uri
import android.os.SystemClock
import android.view.View
import androidx.core.os.bundleOf
import androidx.media3.ui.PlayerView
import androidx.navigation.findNavController
import androidx.test.core.app.ActivityScenario
import androidx.test.espresso.Espresso.onView
import androidx.test.espresso.action.ViewActions.click
import androidx.test.espresso.matcher.RootMatchers.isDialog
import androidx.test.espresso.matcher.ViewMatchers.withText
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.tempotunestudio.MainActivity
import com.tempotunestudio.R
import com.tempotunestudio.export.ExportManager
import com.tempotunestudio.processing.ProcessingState
import com.tempotunestudio.processing.VideoProcessor
import com.tempotunestudio.ui.editor.MAX_PREVIEW_BYTES
import org.junit.After
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.nio.ByteBuffer

/**
 * The preview stays open during an export, so if it buffers a large video without a tight
 * limit, the two together run out of memory.
 */
@RunWith(AndroidJUnit4::class)
class LargeVideoTest {

    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val small = File(context.filesDir, "large-test-source.mp4")
    private val large = File(context.filesDir, "large-test.mp4")
    private var scenario: ActivityScenario<MainActivity>? = null
    private var saved: Uri? = null

    @After
    fun cleanUp() {
        scenario?.close()
        saved?.let { context.contentResolver.delete(it, null, null) }
        small.delete()
        large.delete()
        InstrumentationRegistry.getInstrumentation().runOnMainSync { ExportManager.clear() }
        VideoProcessor(context).clearCache()
    }

    @Test
    fun aLargeVideoIsPreviewedWithinTheMemoryLimitAndExported() {
        writeToneVideo(small)
        padVideo(small, large, bytesPerFrame = 700_000)
        assertTrue("Test video is too small", large.length() > 2.5 * MAX_PREVIEW_BYTES)

        scenario = ActivityScenario.launch(MainActivity::class.java).onActivity {
            it.findNavController(R.id.nav_host_fragment)
                .navigate(R.id.editorFragment, bundleOf("videoUri" to Uri.fromFile(large).toString()))
        }
        // Allow for the segment being read when the limit is reached, and for uneven frames
        val buffered = settledPreviewBytes()
        assertTrue("Preview holds $buffered bytes", buffered in 1..(MAX_PREVIEW_BYTES * 5L / 4))

        scenario!!.onActivity { it.findViewById<View>(R.id.btn_export).performClick() }
        onView(withText(R.string.export_video)).inRoot(isDialog()).perform(click())
        var state: ProcessingState? = null
        waitFor("the export", timeoutMs = 60_000) {
            state = ExportManager.status.value?.state
            state is ProcessingState.Success || state is ProcessingState.Error
        }
        assertTrue("Ended with $state", state is ProcessingState.Success)
        saved = (state as ProcessingState.Success).outputUri
    }

    /** Pauses the preview, waits until it stops loading, and estimates what it holds. */
    private fun settledPreviewBytes(): Long {
        var last = -1L
        var steadySince = 0L
        var bytes = 0L
        waitFor("the preview to stop loading", timeoutMs = 30_000) {
            scenario!!.onActivity {
                val player = it.findViewById<PlayerView>(R.id.player_view)?.player
                if (player != null && player.duration > 0) {
                    player.pause()
                    val ahead = player.bufferedPosition - player.currentPosition
                    bytes = ahead * large.length() / player.duration
                    if (ahead != last) steadySince = SystemClock.uptimeMillis()
                    last = ahead
                }
            }
            last > 0 && SystemClock.uptimeMillis() - steadySince > 2_000
        }
        return bytes
    }

    /** Copies a video, adding filler to each frame that decoders skip, so the file is large. */
    private fun padVideo(source: File, target: File, bytesPerFrame: Int) {
        // H.264 NAL unit type 12 is filler data: 0xFF bytes and a closing 0x80
        val filler = ByteArray(bytesPerFrame) { 0xFF.toByte() }
        byteArrayOf(0, 0, 0, 1, 12).copyInto(filler)
        filler[bytesPerFrame - 1] = 0x80.toByte()

        val extractor = MediaExtractor().apply { setDataSource(source.path) }
        val muxer = MediaMuxer(target.path, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)
        val isVideo = (0 until extractor.trackCount).map { track ->
            val format = extractor.getTrackFormat(track)
            extractor.selectTrack(track)
            muxer.addTrack(format)
            format.getString(MediaFormat.KEY_MIME) == MediaFormat.MIMETYPE_VIDEO_AVC
        }
        assertTrue("Needs an H.264 video", isVideo.any { it })
        muxer.start()
        val buffer = ByteBuffer.allocateDirect(1024 * 1024 + bytesPerFrame)
        val info = MediaCodec.BufferInfo()
        while (true) {
            buffer.clear()
            var size = extractor.readSampleData(buffer, 0)
            if (size < 0) break
            val track = extractor.sampleTrackIndex
            if (isVideo[track]) {
                buffer.limit(buffer.capacity())
                buffer.position(size)
                buffer.put(filler)
                size += filler.size
            }
            buffer.position(0).limit(size)
            val key = extractor.sampleFlags and MediaExtractor.SAMPLE_FLAG_SYNC != 0
            info.set(0, size, extractor.sampleTime, if (key) MediaCodec.BUFFER_FLAG_KEY_FRAME else 0)
            muxer.writeSampleData(track, buffer, info)
            extractor.advance()
        }
        muxer.stop()
        muxer.release()
        extractor.release()
    }

    private fun waitFor(what: String, timeoutMs: Long, condition: () -> Boolean) {
        val deadline = SystemClock.uptimeMillis() + timeoutMs
        while (!condition()) {
            if (SystemClock.uptimeMillis() > deadline) throw AssertionError("Timed out waiting for $what")
            SystemClock.sleep(100)
        }
    }
}
