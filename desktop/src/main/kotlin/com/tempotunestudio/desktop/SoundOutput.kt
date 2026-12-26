package com.tempotunestudio.desktop

import javax.sound.sampled.AudioFormat
import javax.sound.sampled.AudioSystem
import javax.sound.sampled.SourceDataLine

/** Where the preview's sound goes. Only [playedFrames] is used from more than one thread. */
interface SoundOutput : AutoCloseable {
    fun start()
    fun stop()

    /** Queues as many samples as fit without waiting, and returns how many. */
    fun write(samples: ShortArray, offset: Int): Int

    /** Throws away queued sound. Call while stopped. */
    fun flush()

    /** Frames accepted so far, less those thrown away by [flush]. */
    val writtenFrames: Long

    /** How many of [writtenFrames] have been heard. */
    fun playedFrames(): Long
}

/** The computer's speakers or headphones. */
class SpeakerOutput(private val rate: Int, private val channels: Int) : SoundOutput {

    private val line: SourceDataLine
    private val frameBytes = channels * 2
    override var writtenFrames = 0L
        private set

    // The system may restart or continue its own count after a flush, so allow for either
    private var lineOffset = 0L

    // The system reports progress in steps; the time since the last one fills them in
    private var lastReported = 0L
    private var lastReportNanos = 0L
    private var lastReturned = 0L
    private var running = false

    init {
        val format = AudioFormat(rate.toFloat(), 16, channels, true, false)
        line = AudioSystem.getSourceDataLine(format)
        // A new pitch or tempo is only heard once the queue has played out. The Android
        // preview queues 100 to 150 ms for the same reason.
        line.open(format, rate * QUEUE_MS / 1000 * frameBytes)
    }

    @Synchronized
    override fun start() {
        line.start()
        running = true
        lastReportNanos = System.nanoTime()
    }

    @Synchronized
    override fun stop() {
        line.stop()
        running = false
    }

    override fun write(samples: ShortArray, offset: Int): Int {
        val frames = minOf((samples.size - offset) / channels, line.available() / frameBytes)
        if (frames <= 0) return 0
        val bytes = ByteArray(frames * frameBytes)
        for (i in 0 until frames * channels) {
            val sample = samples[offset + i].toInt()
            bytes[2 * i] = sample.toByte()
            bytes[2 * i + 1] = (sample shr 8).toByte()
        }
        val written = line.write(bytes, 0, bytes.size) / frameBytes
        synchronized(this) { writtenFrames += written }
        return written * channels
    }

    @Synchronized
    override fun flush() {
        val played = playedFrames()
        line.flush()
        writtenFrames = played
        lineOffset = played - line.longFramePosition
        lastReported = played
    }

    @Synchronized
    override fun playedFrames(): Long {
        val now = System.nanoTime()
        val reported = line.longFramePosition + lineOffset
        if (reported != lastReported) {
            lastReported = reported
            lastReportNanos = now
        }
        val since = if (running) (now - lastReportNanos).coerceIn(0, MAX_FILL_IN_NANOS) else 0
        val estimate = (reported + since * rate / 1_000_000_000).coerceAtMost(writtenFrames)
        // Never step back, which would show as a stutter
        lastReturned = maxOf(lastReturned, estimate)
        return lastReturned
    }

    override fun close() = line.close()

    private companion object {
        const val QUEUE_MS = 120
        const val MAX_FILL_IN_NANOS = 20_000_000L
    }
}
