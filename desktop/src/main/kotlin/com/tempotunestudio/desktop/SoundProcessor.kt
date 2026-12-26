package com.tempotunestudio.desktop

import com.tempotunestudio.processing.semitonesToPitchFactor
import java.nio.ShortBuffer

/** Pitch in semitones and tempo as a multiplier, as in the Android editor. */
data class Edit(val pitch: Float = 0f, val tempo: Float = 1f)

/**
 * Changes pitch and tempo with the same code as the Android app. Samples are interleaved.
 * Export must use this too, so that it sounds exactly like the preview.
 */
class SoundProcessor(rate: Int, private val channels: Int, edit: Edit) {

    // As on Android, untouched sound does not pass through Sonic at all
    private val sonic =
        if (edit == Edit()) null
        else Sonic(rate, channels, edit.tempo, semitonesToPitchFactor(edit.pitch), rate)

    fun process(samples: ShortArray): ShortArray {
        if (sonic == null) return samples
        sonic.queueInput(ShortBuffer.wrap(samples))
        return takeOutput(sonic)
    }

    /** Returns the sound still held back. The processor cannot be used afterwards. */
    fun finish(): ShortArray {
        if (sonic == null) return ShortArray(0)
        sonic.queueEndOfStream()
        return takeOutput(sonic)
    }

    private fun takeOutput(sonic: Sonic): ShortArray {
        val out = ShortArray(sonic.outputSize / Short.SIZE_BYTES)
        if (out.isNotEmpty()) sonic.getOutput(ShortBuffer.wrap(out))
        return out
    }
}
