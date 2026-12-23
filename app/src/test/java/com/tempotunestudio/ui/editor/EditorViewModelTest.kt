package com.tempotunestudio.ui.editor

import android.app.Application
import android.media.MediaMetadataRetriever
import android.net.Uri
import androidx.test.core.app.ApplicationProvider
import app.cash.turbine.test
import com.tempotunestudio.export.ExportFormat
import com.tempotunestudio.export.ExportManager
import com.tempotunestudio.export.ExportService
import com.tempotunestudio.processing.ProcessingState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.shadows.ShadowMediaMetadataRetriever
import org.robolectric.shadows.util.DataSource

/**
 * Unit tests for EditorViewModel.
 *
 * Covers the state changes that were previously untested and led to
 * the pitch/tempo slider bug (sliders updated ViewModel but nothing
 * verified the values were correct).
 */
@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
class EditorViewModelTest {

    private val testDispatcher = StandardTestDispatcher()
    private lateinit var viewModel: EditorViewModel

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        val app = ApplicationProvider.getApplicationContext<Application>()
        viewModel = EditorViewModel(app)
    }

    @After
    fun tearDown() {
        ExportManager.clear()
        Dispatchers.resetMain()
    }

    // ── Exports outlive the editor ───────────────────────────────────────────

    private val video = "content://media/video/1"

    @Test
    fun `export starts the export service with the slider values`() = runTest {
        viewModel.loadLocalVideo(video)
        viewModel.setTempo(1.5f)
        viewModel.setPitch(3f)
        viewModel.export()

        val app = ApplicationProvider.getApplicationContext<Application>()
        val intent = shadowOf(app).nextStartedService
        assertEquals(ExportService::class.java.name, intent.component?.className)
        assertEquals(1.5f, intent.getFloatExtra("tempo", 0f))
        assertEquals(3f, intent.getFloatExtra("pitch", 0f))
        assertEquals("VIDEO", intent.getStringExtra("format"))
        assertTrue(ExportManager.isRunning)
    }

    @Test
    fun `sound only is passed to the export service`() = runTest {
        viewModel.loadLocalVideo(video)
        viewModel.exportFormat = ExportFormat.AUDIO
        viewModel.export()

        val app = ApplicationProvider.getApplicationContext<Application>()
        assertEquals("AUDIO", shadowOf(app).nextStartedService.getStringExtra("format"))
    }

    @Test
    fun `reopening a video shows its running export`() = runTest {
        ExportManager.update(video, ProcessingState.Processing(40, "Processing"))
        viewModel.loadLocalVideo(video)
        assertEquals(ProcessingState.Processing(40, "Processing"), viewModel.processingState.value)
    }

    @Test
    fun `another video's export is not shown and blocks a second one`() = runTest {
        ExportManager.update("content://other", ProcessingState.Processing(40, "Processing"))
        viewModel.loadLocalVideo(video)
        assertTrue(viewModel.processingState.value is ProcessingState.Idle)

        viewModel.export()
        assertTrue(viewModel.processingState.value is ProcessingState.Error)
        assertEquals("content://other", ExportManager.status.value?.source)
    }

    @Test
    fun `cancelled export returns the editor to Idle`() = runTest {
        ExportManager.update(video, ProcessingState.Processing(40, "Processing"))
        viewModel.loadLocalVideo(video)
        testDispatcher.scheduler.advanceUntilIdle()
        ExportManager.clear()
        testDispatcher.scheduler.advanceUntilIdle()
        assertTrue(viewModel.processingState.value is ProcessingState.Idle)
    }

    @Test
    fun `a result is shown once`() = runTest {
        val done = ProcessingState.Success(Uri.parse("content://media/video/2"), ExportFormat.VIDEO)
        ExportManager.update(video, done)
        viewModel.loadLocalVideo(video)
        assertEquals(done, viewModel.processingState.value)

        viewModel.resetState()
        assertNull(ExportManager.status.value)
    }

    // ── Picked and shared files ──────────────────────────────────────────────

    @Test
    fun `a file with sound opens in the editor`() = runTest {
        val app = ApplicationProvider.getApplicationContext<Application>()
        ShadowMediaMetadataRetriever.addMetadata(
            DataSource.toDataSource(app, Uri.parse(video)),
            MediaMetadataRetriever.METADATA_KEY_HAS_AUDIO, "yes"
        )
        viewModel.localVideoPath.test {
            awaitItem() // initial null
            viewModel.openLocalVideo(video)
            assertEquals(video, awaitItem())
        }
    }

    @Test
    fun `a file without sound is refused`() = runTest {
        viewModel.processingState.test {
            awaitItem() // initial Idle
            viewModel.openLocalVideo("content://media/video/silent")
            assertTrue(awaitItem() is ProcessingState.LoadFailed)
        }
        assertNull(viewModel.localVideoPath.value)
    }

    // ── Initial state ────────────────────────────────────────────────────────

    @Test
    fun `initial pitch is 0 semitones`() = runTest {
        assertEquals(0f, viewModel.pitch.value)
    }

    @Test
    fun `initial tempo is 1x (100 percent)`() = runTest {
        assertEquals(1f, viewModel.tempo.value)
    }

    @Test
    fun `initial localVideoPath is null`() = runTest {
        assertNull(viewModel.localVideoPath.value)
    }

    @Test
    fun `initial processing state is Idle`() = runTest {
        assertTrue(viewModel.processingState.value is ProcessingState.Idle)
    }

    // ── Pitch ────────────────────────────────────────────────────────────────

    @Test
    fun `setPitch emits new semitone value`() = runTest {
        viewModel.pitch.test {
            awaitItem() // consume initial 0f
            viewModel.setPitch(5f)
            assertEquals(5f, awaitItem())
        }
    }

    @Test
    fun `setPitch negative semitones is accepted`() = runTest {
        viewModel.setPitch(-7f)
        assertEquals(-7f, viewModel.pitch.value)
    }

    @Test
    fun `setPitch to 0 resets pitch`() = runTest {
        viewModel.setPitch(12f)
        viewModel.setPitch(0f)
        assertEquals(0f, viewModel.pitch.value)
    }

    // ── Tempo ────────────────────────────────────────────────────────────────

    @Test
    fun `setTempo emits new multiplier value`() = runTest {
        viewModel.tempo.test {
            awaitItem() // consume initial 1f
            viewModel.setTempo(1.5f)
            assertEquals(1.5f, awaitItem())
        }
    }

    @Test
    fun `setTempo slow motion value is accepted`() = runTest {
        viewModel.setTempo(0.5f)
        assertEquals(0.5f, viewModel.tempo.value)
    }

    @Test
    fun `setTempo to 1 resets tempo`() = runTest {
        viewModel.setTempo(2f)
        viewModel.setTempo(1f)
        assertEquals(1f, viewModel.tempo.value)
    }

    // ── − and + buttons ──────────────────────────────────────────────────────

    @Test
    fun `pitch steps by half a semitone and stops at the ends`() = runTest {
        viewModel.stepPitch(1)
        assertEquals(0.5f, viewModel.pitch.value)
        viewModel.setPitch(-12f)
        viewModel.stepPitch(-1)
        assertEquals(-12f, viewModel.pitch.value)
    }

    @Test
    fun `tempo steps by exactly 1 percent and stops at the ends`() = runTest {
        repeat(7) { viewModel.stepTempo(1) }
        assertEquals(1.07f, viewModel.tempo.value)
        repeat(7) { viewModel.stepTempo(-1) }
        assertEquals(1f, viewModel.tempo.value)
        viewModel.setTempo(2f)
        viewModel.stepTempo(1)
        assertEquals(2f, viewModel.tempo.value)
    }

    // ── Presets ──────────────────────────────────────────────────────────────

    @Test
    fun `a preset sets pitch and tempo together`() = runTest {
        viewModel.setPitch(7f)
        viewModel.applyPreset(Preset.SLOWED)
        assertEquals(-2f, viewModel.pitch.value)
        assertEquals(0.85f, viewModel.tempo.value)

        viewModel.applyPreset(Preset.ORIGINAL)
        assertEquals(0f, viewModel.pitch.value)
        assertEquals(1f, viewModel.tempo.value)
    }

    @Test
    fun `a preset is recognised when the buttons reach its values`() = runTest {
        repeat(25) { viewModel.stepTempo(-1) }
        assertTrue(Preset.PRACTICE.matches(viewModel.pitch.value, viewModel.tempo.value))
        viewModel.stepTempo(1)
        assertTrue(Preset.entries.none { it.matches(viewModel.pitch.value, viewModel.tempo.value) })
    }

    @Test
    fun `every preset is in range and different`() {
        Preset.entries.forEach {
            assertTrue(it.name, it.semitones in -12f..12f && it.tempo in 0.5f..2f)
        }
        val values = Preset.entries.map { it.semitones to it.tempo }
        assertEquals(values.size, values.toSet().size)
    }

    // ── Load local video ─────────────────────────────────────────────────────

    @Test
    fun `loadLocalVideo sets path and transitions to Idle`() = runTest {
        val uri = "content://media/external/video/1234"
        viewModel.loadLocalVideo(uri)

        assertEquals(uri, viewModel.localVideoPath.value)
        assertTrue(viewModel.processingState.value is ProcessingState.Idle)
    }

    @Test
    fun `loadLocalVideo emits path through flow`() = runTest {
        viewModel.localVideoPath.test {
            awaitItem() // initial null
            viewModel.loadLocalVideo("content://media/video/1")
            assertEquals("content://media/video/1", awaitItem())
        }
    }

    // ── Export without video ─────────────────────────────────────────────────

    @Test
    fun `export with no video loaded emits Error state`() = runTest {
        viewModel.processingState.test {
            awaitItem() // initial Idle
            viewModel.export()
            testDispatcher.scheduler.advanceUntilIdle()
            val state = awaitItem()
            assertTrue("Expected Error but got $state", state is ProcessingState.Error)
            val error = state as ProcessingState.Error
            assertTrue(error.message.contains("No video", ignoreCase = true))
        }
    }

    // ── Reset state ──────────────────────────────────────────────────────────

    @Test
    fun `resetState returns processing state to Idle`() = runTest {
        // Manually put it into an error state first
        viewModel.export()
        testDispatcher.scheduler.advanceUntilIdle()
        assertTrue(viewModel.processingState.value is ProcessingState.Error)

        viewModel.resetState()
        assertTrue(viewModel.processingState.value is ProcessingState.Idle)
    }
}
