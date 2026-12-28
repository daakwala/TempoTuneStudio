package com.tempotunestudio.processing

import androidx.media3.common.C
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.audio.AudioProcessor
import androidx.media3.common.audio.AudioProcessor.AudioFormat
import androidx.media3.common.audio.SonicAudioProcessor
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import java.nio.ByteBuffer
import java.nio.ByteOrder

@RunWith(RobolectricTestRunner::class)
class SmoothPitchTest {

    /** Exports use Media3's processor, and must sound like the preview. */
    @Test
    fun fixedValuesSoundTheSameAsInAnExport() {
        val edits = listOf(
            edit(5f), edit(-2f, 0.85f), edit(3f, 1.25f), edit(0f, 0.5f), edit(12f, 2f),
            edit(-12f, 0.75f), edit(0.5f), edit(0f, 1.01f), edit(-5f, 1.6f)
        )
        for (rate in listOf(44_100, 48_000)) for (channels in 1..2) for (edit in edits) {
            val format = AudioFormat(rate, channels, C.ENCODING_PCM_16BIT)
            val signal = signal(rate * 2, channels)
            val export = SonicAudioProcessor().apply {
                setSpeed(edit.speed)
                setPitch(edit.pitch)
            }
            val preview = SmoothPitchProcessor().apply { apply(edit) }
            assertArrayEquals(
                "$edit at $rate Hz with $channels channels",
                playAll(export, format, signal), playAll(preview, format, signal)
            )
        }
    }

    @Test
    fun uneditedSoundIsUntouched() {
        val format = AudioFormat(48_000, 2, C.ENCODING_PCM_16BIT)
        val signal = signal(48_000, 2)
        assertArrayEquals(signal, playAll(SmoothPitchProcessor(), format, signal))
    }

    /** Otherwise the pictures would drift away from the sound with every change. */
    @Test
    fun positionMatchesTheSoundAfterChanges() {
        val rate = 48_000
        val processor = SmoothPitchProcessor()
        processor.configure(AudioFormat(rate, 1, C.ENCODING_PCM_16BIT))
        processor.flush()
        val edits = listOf(edit(4f, 1.5f), edit(-3f, 0.7f), edit(0f), edit(0f, 2f), edit(0f, 0.5f))
        var framesIn = 0L
        var reachedUs = 0.0
        repeat(20) { n ->
            val edit = edits[n % edits.size]
            processor.expectChange(edit)
            processor.queueEndOfStream()
            // Comes from before the change, but the new values already apply to it
            reachedUs += processor.output().size * 1e6 / rate * edit.speed
            processor.apply(edit)
            processor.flush()
            val changedAtUs = framesIn * 1e6 / rate
            assertEquals("Change $n", reachedUs, changedAtUs + processor.mediaDurationUs(0), 5_000.0)

            var framesOut = 0
            for (chunk in signal(rate, 1).toList().chunked(1024)) {
                processor.queueInput(buffer(chunk.toShortArray()))
                framesOut += processor.output().size
                framesIn += chunk.size
            }
            val playedUs = framesOut * 1_000_000L / rate
            reachedUs = changedAtUs + processor.mediaDurationUs(playedUs)
            val ideal = changedAtUs + processor.mediaDurationUs(0) + playedUs * edit.speed
            assertEquals("After $n", ideal, reachedUs, 30_000.0)
        }
    }

    @Test
    fun jumpingElsewhereDropsTheOldSound() {
        val format = AudioFormat(48_000, 1, C.ENCODING_PCM_16BIT)
        val processor = SmoothPitchProcessor().apply { apply(edit(3f)) }
        processor.configure(format)
        processor.flush()
        processor.queueInput(buffer(signal(5000, 1)))
        processor.expectChange(edit(5f))
        processor.queueEndOfStream()
        // A seek flushes before the sink has applied the change
        processor.flush()
        processor.queueInput(buffer(ShortArray(5000)))
        assertEquals(0, processor.output().maxOf { it.toInt() })
    }

    private fun edit(semitones: Float, tempo: Float = 1f) =
        PlaybackParameters(tempo, semitonesToPitchFactor(semitones))

    private fun playAll(processor: AudioProcessor, format: AudioFormat, signal: ShortArray): ShortArray {
        processor.configure(format)
        processor.flush()
        val result = ArrayList<Short>()
        for (start in signal.indices step 1024 * format.channelCount) {
            val end = minOf(start + 1024 * format.channelCount, signal.size)
            processor.queueInput(buffer(signal.copyOfRange(start, end)))
            result += processor.output().asList()
        }
        processor.queueEndOfStream()
        result += processor.output().asList()
        return result.toShortArray()
    }

    private fun AudioProcessor.output(): ShortArray {
        val shorts = getOutput().asShortBuffer()
        return ShortArray(shorts.remaining()).also { shorts.get(it) }
    }

    private fun buffer(samples: ShortArray): ByteBuffer =
        ByteBuffer.allocateDirect(samples.size * 2).order(ByteOrder.nativeOrder())
            .apply { asShortBuffer().put(samples) }

    /** A saw wave that changes its pitch now and then, with some noise. */
    private fun signal(frames: Int, channels: Int): ShortArray {
        var noise = 12345
        return ShortArray(frames * channels) { i ->
            val frame = i / channels
            val period = 100 + frame / 9000 * 37 + i % channels * 11
            noise = noise * 1103515245 + 12345
            (frame % period * 16000 / period - 8000 + (noise shr 16) % 3000).toShort()
        }
    }
}
