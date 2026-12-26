package com.tempotunestudio.desktop

import java.io.File
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import kotlin.concurrent.thread

/**
 * Plays a file with live pitch and tempo. The sound sets the pace, and each picture is shown
 * when the sound reaches it, so the two cannot drift apart.
 *
 * Sound and pictures are decoded on a thread each. The other functions can be called from
 * anywhere and return at once.
 */
class PreviewPlayer(
    private val file: File,
    val info: MediaInfo,
    openOutput: (rate: Int, channels: Int) -> SoundOutput = ::SpeakerOutput
) : AutoCloseable {

    /** Pitch and tempo. A change is heard once the sound already queued has played. */
    @Volatile
    var edit = Edit()

    @Volatile
    var isPlaying = false
        private set

    /** Set if playing had to stop, with a message for the user. */
    @Volatile
    var error: String? = null
        private set

    /** Pictures left out because the computer could not keep up. */
    val skippedFrames = AtomicInteger()

    private class Seek(val targetUs: Long)

    @Volatile
    private var seek = Seek(0)

    @Volatile
    private var soundSeek: Seek? = null   // the last one the sound has carried out

    @Volatile
    private var closed = false

    private val output = openOutput(info.soundRate, info.soundChannels)
    private val clock = PlaybackClock(info.soundRate)
    private val nextFrame = AtomicReference<VideoFrame?>()

    private val threads = listOfNotNull(
        thread(name = "preview-sound", isDaemon = true) { guard(::playSound) },
        info.picture?.let {
            thread(name = "preview-pictures", isDaemon = true) { guard { playPictures(it) } }
        }
    )

    fun play() {
        if (positionUs() >= info.durationUs - END_MARGIN_US) seekTo(0)
        isPlaying = true
    }

    fun pause() {
        isPlaying = false
    }

    fun seekTo(timeUs: Long) {
        seek = Seek(timeUs.coerceIn(0, info.durationUs))
    }

    /** The position in the file of the sound being heard now. */
    fun positionUs(): Long {
        val wanted = seek
        if (soundSeek !== wanted) return wanted.targetUs
        return clock.mediaUs(output.playedFrames()).coerceIn(0, info.durationUs)
    }

    /** The picture to show from now on, or null if it has not changed since the last call. */
    fun takeFrame(): VideoFrame? = nextFrame.getAndSet(null)

    override fun close() {
        closed = true
        threads.forEach { it.join() }
        output.close()
    }

    private fun guard(work: () -> Unit) {
        try {
            work()
        } catch (e: Exception) {
            e.printStackTrace()
            error = "This file can't be played"
            isPlaying = false
        }
    }

    private fun playSound() = SoundReader(file, info).use { reader ->
        val channels = info.soundChannels
        var current = edit
        var processor = SoundProcessor(info.soundRate, channels, current)
        var pending = ShortArray(0)
        var pendingFrom = 0
        var mediaUs = 0L         // how far into the file the processor has been fed
        var sourceEnded = false
        var running = false

        fun queue(samples: ShortArray) {
            pending = pending.copyOfRange(pendingFrom, pending.size) + samples
            pendingFrom = 0
        }

        fun pendingFrames() = (pending.size - pendingFrom) / channels

        while (!closed) {
            val wanted = seek
            if (soundSeek !== wanted) {
                if (running) output.stop()
                running = false
                output.flush()
                reader.seek(wanted.targetUs)
                pending = ShortArray(0)
                pendingFrom = 0
                mediaUs = wanted.targetUs
                sourceEnded = false
                current = edit
                processor = SoundProcessor(info.soundRate, channels, current)
                clock.restart(output.writtenFrames, mediaUs, current.tempo)
                soundSeek = wanted
            }

            if (isPlaying != running) {
                running = isPlaying
                if (running) output.start() else output.stop()
            }
            if (!running) {
                Thread.sleep(IDLE_MS)
                continue
            }

            if (pendingFrames() > 0) {
                val written = output.write(pending, pendingFrom)
                pendingFrom += written
                if (written == 0) Thread.sleep(QUEUE_POLL_MS)
                continue
            }

            val asked = edit
            if (asked != current) {
                // What was fed in so far still comes out with the old values
                queue(processor.finish())
                clock.change(output.writtenFrames + pendingFrames(), mediaUs, asked.tempo)
                processor = SoundProcessor(info.soundRate, channels, asked)
                current = asked
                continue
            }

            if (!sourceEnded) {
                val chunk = reader.read()
                if (chunk == null) {
                    sourceEnded = true
                    continue
                }
                // Keeps the pictures in step if the sound starts late or has a hole in it
                val gapUs = chunk.timeUs - mediaUs
                if (gapUs > MAX_GAP_US) {
                    queue(processor.process(silence(gapUs)))
                    mediaUs = chunk.timeUs
                }
                queue(processor.process(chunk.samples))
                mediaUs += chunk.samples.size / channels * 1_000_000L / info.soundRate
            } else if (mediaUs < info.durationUs) {
                // The pictures go on after the sound has ended
                val restUs = minOf(info.durationUs - mediaUs, SILENCE_US)
                queue(processor.process(silence(restUs)))
                mediaUs += restUs
            } else {
                queue(processor.finish())
                while (!closed && isPlaying && seek === wanted && pendingFrames() > 0) {
                    pendingFrom += output.write(pending, pendingFrom)
                    Thread.sleep(QUEUE_POLL_MS)
                }
                awaitQueuePlayed(wanted)
                processor = SoundProcessor(info.soundRate, channels, current)
                if (seek === wanted) isPlaying = false
            }
        }
    }

    private fun awaitQueuePlayed(playing: Seek) {
        while (!closed && isPlaying && seek === playing && output.playedFrames() < output.writtenFrames) {
            Thread.sleep(QUEUE_POLL_MS)
        }
    }

    private fun silence(us: Long) =
        ShortArray((us * info.soundRate / 1_000_000).toInt() * info.soundChannels)

    private fun playPictures(picture: PictureInfo) = PictureReader(file, picture).use { reader ->
        var current: Seek? = null
        var waiting: VideoFrame? = null
        var ended = false

        while (!closed) {
            val wanted = seek
            if (current !== wanted) {
                current = wanted
                reader.seek(wanted.targetUs)
                // Show where the seek landed at once, also while paused
                val first = reader.read(skipUntilUs = wanted.targetUs - SEEK_MARGIN_US)
                if (first != null) nextFrame.set(first)
                waiting = null
                ended = first == null
            } else if (waiting == null) {
                if (ended) {
                    Thread.sleep(IDLE_MS)
                } else {
                    waiting = reader.read()
                    ended = waiting == null
                }
            } else {
                val lateUs = positionUs() - waiting.timeUs
                when {
                    lateUs < 0 -> Thread.sleep(PICTURE_POLL_MS)
                    lateUs > MAX_LATE_US -> {
                        skippedFrames.incrementAndGet()
                        waiting = reader.read(skipUntilUs = waiting.timeUs + lateUs)
                        ended = waiting == null
                    }
                    else -> {
                        nextFrame.set(waiting)
                        waiting = null
                    }
                }
            }
        }
    }

    private companion object {
        const val IDLE_MS = 5L
        const val QUEUE_POLL_MS = 4L
        const val PICTURE_POLL_MS = 1L
        const val MAX_GAP_US = 40_000L
        const val SILENCE_US = 20_000L
        const val MAX_LATE_US = 80_000L
        const val END_MARGIN_US = 50_000L
        const val SEEK_MARGIN_US = 1_000L
    }
}
