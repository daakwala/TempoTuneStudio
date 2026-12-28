package com.tempotunestudio.ui.editor

import androidx.media3.common.C
import androidx.media3.common.Format
import androidx.media3.common.MimeTypes
import androidx.media3.common.PlaybackParameters
import androidx.media3.exoplayer.audio.AudioSink
import androidx.media3.exoplayer.audio.DefaultAudioSink
import androidx.test.core.app.ApplicationProvider
import com.tempotunestudio.processing.semitonesToPitchFactor
import org.junit.After
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.shadows.ShadowAudioTrack
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.pow
import kotlin.math.sin

private const val RATE = 44_100
private const val LOUDNESS = 16_000
private const val STEP = 2 * PI * 220 / RATE

/** Listens to what the preview hands to the phone while the controls are dragged. */
@RunWith(RobolectricTestRunner::class)
class PreviewSinkTest {

    private val played = ByteArrayOutputStream()
    private val listener =
        ShadowAudioTrack.OnAudioDataWrittenListener { _, data, _ -> played.write(data) }

    private val drag = listOf(
        edit(0f), edit(0.5f), edit(1f), edit(1.5f), edit(3f), edit(12f), edit(7f), edit(0f),
        edit(-0.5f), edit(-7f), edit(-12f), edit(-3f), edit(0f, 1.01f), edit(0f, 1.4f),
        edit(0f, 2f), edit(0f, 0.9f), edit(0f, 0.5f), edit(5f, 0.75f), edit(-2f, 1.3f),
        edit(0f), edit(3f), edit(0f)
    )

    @Before
    fun listen() = ShadowAudioTrack.addAudioDataListener(listener)

    @After
    fun stopListening() = ShadowAudioTrack.removeAudioDataListener(listener)

    @Test
    fun changingPitchAndTempoWhileSoundPlaysMakesNoScratch() {
        for (channels in 1..2) {
            val sharpest = sharpestBend(buildPreviewSink(ApplicationProvider.getApplicationContext()), channels)
            assertTrue("$sharpest sharper than expected with $channels channels", sharpest < 30)
        }
    }

    /** Shows that the test above can hear a scratch. */
    @Test
    fun theUsualSinkScratches() {
        val usual = DefaultAudioSink.Builder(ApplicationProvider.getApplicationContext()).build()
        val sharpest = sharpestBend(usual, channels = 1)
        assertTrue("Only $sharpest sharper than expected", sharpest > 1000)
    }

    /**
     * Drags the controls through a steady tone, and returns by how much the wave bends more
     * sharply than the tone at its highest pitch and a change of pitch can explain.
     */
    private fun sharpestBend(sink: AudioSink, channels: Int): Double {
        sink.configure(
            Format.Builder().setSampleMimeType(MimeTypes.AUDIO_RAW).setPcmEncoding(C.ENCODING_PCM_16BIT)
                .setChannelCount(channels).setSampleRate(RATE).build(),
            0, null
        )
        sink.play()
        // Where in the output each pair of values begins, to know what is natural there
        val starts = ArrayList<Int>()
        played.reset()
        var frame = 0
        for (edit in drag) {
            starts += played.size() / 2 / channels
            sink.setPlaybackParameters(edit)
            repeat(4) {
                val tone = ByteBuffer.allocateDirect(1024 * channels * 2).order(ByteOrder.LITTLE_ENDIAN)
                val timeUs = frame * 1_000_000L / RATE
                repeat(1024) {
                    val sample = (LOUDNESS * sin(frame++ * STEP)).toInt().toShort()
                    repeat(channels) { tone.putShort(sample) }
                }
                tone.flip()
                var tries = 0
                while (!sink.handleBuffer(tone, timeUs, 1)) check(tries++ < 1000) { "Stuck" }
            }
        }
        starts += Int.MAX_VALUE
        sink.reset()

        val sound = ByteBuffer.wrap(played.toByteArray()).order(ByteOrder.nativeOrder()).asShortBuffer()
        val frames = sound.remaining() / channels
        assertTrue("Only $frames frames were played", frames > RATE)
        var sharpest = 0.0
        var part = 0
        for (i in 2 until frames) {
            if (i >= starts[part + 1]) part++
            val pitch = drag[part].pitch
            val previous = drag[max(0, part - 1)].pitch
            val natural = LOUDNESS * (STEP * max(pitch, previous)).pow(2) +
                LOUDNESS * STEP * abs(pitch - previous)
            val bend = sound[(i - 2) * channels] - 2 * sound[(i - 1) * channels] + sound[i * channels]
            sharpest = max(sharpest, abs(bend) - natural)
        }
        return sharpest
    }

    private fun edit(semitones: Float, tempo: Float = 1f) =
        PlaybackParameters(tempo, semitonesToPitchFactor(semitones))
}
