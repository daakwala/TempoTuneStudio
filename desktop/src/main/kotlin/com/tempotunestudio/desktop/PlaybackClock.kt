package com.tempotunestudio.desktop

/**
 * Translates how much sound the speakers have played into a position in the file. The tempo
 * can change at any moment, so each stretch of output remembers where in the file it began.
 */
class PlaybackClock(private val rate: Int) {

    private class Stretch(val firstFrame: Long, val mediaUs: Long, val tempo: Float)

    private val stretches = ArrayDeque<Stretch>()

    /** Forgets everything and starts at [mediaUs], for example after a seek. */
    @Synchronized
    fun restart(firstFrame: Long, mediaUs: Long, tempo: Float) {
        stretches.clear()
        stretches.add(Stretch(firstFrame, mediaUs, tempo))
    }

    /** From output frame [firstFrame] on, the sound comes from [mediaUs] at [tempo]. */
    @Synchronized
    fun change(firstFrame: Long, mediaUs: Long, tempo: Float) {
        stretches.add(Stretch(firstFrame, mediaUs, tempo))
    }

    /** The position in the file of output frame [playedFrame]. */
    @Synchronized
    fun mediaUs(playedFrame: Long): Long {
        while (stretches.size > 1 && stretches[1].firstFrame <= playedFrame) stretches.removeFirst()
        val current = stretches.firstOrNull() ?: return 0
        val played = (playedFrame - current.firstFrame).coerceAtLeast(0)
        val position = current.mediaUs + (played * 1_000_000.0 / rate * current.tempo).toLong()
        val next = stretches.getOrNull(1) ?: return position
        return position.coerceAtMost(next.mediaUs)
    }
}
