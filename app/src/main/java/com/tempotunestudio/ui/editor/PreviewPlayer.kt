package com.tempotunestudio.ui.editor

import android.content.Context
import androidx.annotation.OptIn
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.DefaultLoadControl
import androidx.media3.exoplayer.DefaultRenderersFactory
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.audio.AudioSink
import androidx.media3.exoplayer.audio.DefaultAudioSink
import androidx.media3.exoplayer.audio.DefaultAudioTrackBufferSizeProvider
import androidx.media3.exoplayer.audio.ForwardingAudioSink
import com.tempotunestudio.processing.SmoothPitchChain
import com.tempotunestudio.processing.SmoothPitchProcessor

// ExoPlayer queues 250 to 750 ms of finished sound by default
private const val MIN_QUEUE_US = 100_000
private const val MAX_QUEUE_US = 150_000

/** Changes pitch and tempo without a break in the sound, which could be heard as a scratch. */
@OptIn(UnstableApi::class)
internal fun buildPreviewSink(context: Context): AudioSink {
    val smooth = SmoothPitchProcessor()
    val sink = DefaultAudioSink.Builder(context)
        .setAudioProcessorChain(SmoothPitchChain(smooth))
        .setAudioTrackBufferSizeProvider(
            DefaultAudioTrackBufferSizeProvider.Builder()
                .setMinPcmBufferDurationUs(MIN_QUEUE_US)
                .setMaxPcmBufferDurationUs(MAX_QUEUE_US)
                .build()
        )
        .build()
    // The sink ends the sound in the same way for a change of values as at the end of the file,
    // so the processor has to be told which one it is
    return object : ForwardingAudioSink(sink) {
        override fun setPlaybackParameters(playbackParameters: PlaybackParameters) {
            smooth.expectChange(playbackParameters)
            super.setPlaybackParameters(playbackParameters)
        }

        override fun playToEndOfStream() {
            smooth.expectEnd()
            super.playToEndOfStream()
        }
    }
}

/**
 * How much of the file the preview may hold in memory. ExoPlayer allows itself up to 144 MB by
 * default, and so does an export, which runs while the preview is still open. Together that is
 * more than the 256 MB many phones allow an app, so exporting a large video crashed.
 */
internal const val MAX_PREVIEW_BYTES = 32 * 1024 * 1024

/**
 * A player with little sound queued ahead. A new pitch or tempo is only heard once the
 * queue has played out, so a long one makes the controls and the compare button lag.
 */
@OptIn(UnstableApi::class)
fun buildPreviewPlayer(context: Context): ExoPlayer {
    val renderers = object : DefaultRenderersFactory(context) {
        override fun buildAudioSink(
            context: Context, enableFloatOutput: Boolean, enableAudioTrackPlaybackParams: Boolean
        ): AudioSink = buildPreviewSink(context)
    }
    return ExoPlayer.Builder(context, renderers)
        .setLoadControl(
            DefaultLoadControl.Builder().setTargetBufferBytes(MAX_PREVIEW_BYTES).build()
        )
        .build()
}
