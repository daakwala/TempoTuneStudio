package com.tempotunestudio.processing

import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.audio.AudioProcessor
import androidx.media3.common.audio.AudioProcessor.AudioFormat
import androidx.media3.common.audio.AudioProcessorChain
import androidx.media3.common.audio.BaseAudioProcessor
import androidx.media3.common.util.UnstableApi
import java.nio.ByteBuffer

// With less sound than this, its length says little about the tempo
private const val MIN_FRAMES_TO_MEASURE = 512

/**
 * Changes pitch and tempo like Media3's SonicAudioProcessor, but new values carry on from the
 * sound before them. Media3 pads the sound with silence, cuts it off and starts again, which can
 * be heard as a scratch.
 *
 * For every change, the player's sink ends the stream, takes the remaining output, applies the
 * values and flushes. If [expectChange] announced that, no sound is ended or thrown away.
 * Everything is called on the playback thread.
 */
@OptIn(UnstableApi::class)
class SmoothPitchProcessor : BaseAudioProcessor() {

    private var values = PlaybackParameters.DEFAULT
    private var expected: PlaybackParameters? = null
    private var changing = false
    private var applied = false

    // Untouched sound does not pass through Sonic at all until the first change
    private var sonic: Sonic? = null
    private var sonicFormat = AudioFormat.NOT_SET

    // Counted since the last flush, in frames
    private var framesIn = 0L
    private var framesOut = 0L
    private var framesHeldBefore = 0

    /** The next end of the stream is only there to change to [next]. */
    fun expectChange(next: PlaybackParameters) {
        // If the end has come already, the sink skips to the latest values
        if (changing) sonic?.changeTo(next.speed, next.pitch) else expected = next
    }

    /** The next end of the stream is the end of the sound. */
    fun expectEnd() {
        expected = null
    }

    /** Sets the values to use from the next flush. */
    fun apply(next: PlaybackParameters) {
        values = next
        applied = true
    }

    /** How much of the file was played in [playoutUs] since the last flush. */
    fun mediaDurationUs(playoutUs: Long): Long {
        if (inputAudioFormat == AudioFormat.NOT_SET) return playoutUs
        val played = if (framesOut >= MIN_FRAMES_TO_MEASURE) {
            val used = framesHeldBefore + framesIn - framesHeld()
            playoutUs.toDouble() * used / framesOut
        } else {
            playoutUs.toDouble() * values.speed
        }
        // The sink counts from the sound put in after the flush, but this was still to come out
        val heldBeforeUs = framesHeldBefore * C.MICROS_PER_SECOND / inputAudioFormat.sampleRate
        return played.toLong() - heldBeforeUs
    }

    override fun onConfigure(inputAudioFormat: AudioFormat): AudioFormat {
        if (inputAudioFormat.encoding != C.ENCODING_PCM_16BIT) {
            throw AudioProcessor.UnhandledAudioFormatException(inputAudioFormat)
        }
        return inputAudioFormat
    }

    override fun queueInput(inputBuffer: ByteBuffer) {
        val size = inputBuffer.remaining()
        if (size == 0) return
        framesIn += size / inputAudioFormat.bytesPerFrame
        val sonic = sonic
        if (sonic == null) {
            replaceOutputBuffer(size).put(inputBuffer).flip()
            framesOut += size / inputAudioFormat.bytesPerFrame
        } else {
            sonic.queueInput(inputBuffer.asShortBuffer())
            inputBuffer.position(inputBuffer.limit())
        }
    }

    override fun onQueueEndOfStream() {
        val next = expected
        expected = null
        if (next == null) {
            sonic?.queueEndOfStream()
        } else {
            changing = true
            sonic?.changeTo(next.speed, next.pitch)
        }
    }

    override fun getOutput(): ByteBuffer {
        val size = sonic?.outputSize ?: 0
        if (size > 0) {
            val output = replaceOutputBuffer(size)
            output.limit(size)
            sonic!!.getOutput(output.asShortBuffer())
            framesOut += size / inputAudioFormat.bytesPerFrame
        }
        return super.getOutput()
    }

    override fun isEnded(): Boolean = super.isEnded() && (sonic?.outputSize ?: 0) == 0

    override fun onFlush() {
        // Without new values this is a jump to another place, and the old sound must not go on
        val carriesOn = changing && applied && sonicFormat == inputAudioFormat
        if (!carriesOn) sonic = null
        sonicFormat = inputAudioFormat
        changing = false
        applied = false
        expected = null

        framesHeldBefore = framesHeld()
        framesIn = 0
        framesOut = 0
        sonic?.changeTo(values.speed, values.pitch)
        if (sonic == null && values != PlaybackParameters.DEFAULT) {
            sonic = Sonic(
                inputAudioFormat.sampleRate, inputAudioFormat.channelCount,
                values.speed, values.pitch, inputAudioFormat.sampleRate
            )
        }
    }

    override fun onReset() {
        values = PlaybackParameters.DEFAULT
        sonic = null
        sonicFormat = AudioFormat.NOT_SET
    }

    private fun framesHeld() = sonic?.pendingInputFrameCount ?: 0
}

/** Lets the player's sink use a [SmoothPitchProcessor] in place of Media3's own processors. */
@OptIn(UnstableApi::class)
class SmoothPitchChain(private val smooth: SmoothPitchProcessor) : AudioProcessorChain {
    override fun getAudioProcessors(): Array<AudioProcessor> = arrayOf(smooth)

    override fun applyPlaybackParameters(playbackParameters: PlaybackParameters): PlaybackParameters {
        smooth.apply(playbackParameters)
        return playbackParameters
    }

    override fun getMediaDuration(playoutDuration: Long) = smooth.mediaDurationUs(playoutDuration)

    // The app does not skip silence
    override fun applySkipSilenceEnabled(skipSilenceEnabled: Boolean) = false
    override fun getSkippedOutputFrameCount() = 0L
}
