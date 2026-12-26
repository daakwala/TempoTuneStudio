package com.tempotunestudio.desktop

import java.io.IOException
import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Speakers that play in real time without making a sound, and remember what they played. */
private class SilentOutput(private val rate: Int, private val channels: Int) : SoundOutput {
    private val room = rate * 120 / 1000
    private val heard = ArrayList<Short>()   // first channel only
    private var played = 0.0
    private var since: Long? = null

    @Synchronized
    private fun advance() {
        val from = since ?: return
        val now = System.nanoTime()
        played = (played + (now - from) * rate / 1e9).coerceAtMost(heard.size.toDouble())
        since = now
    }

    @Synchronized override fun start() { since = System.nanoTime() }
    @Synchronized override fun stop() { advance(); since = null }

    @Synchronized
    override fun write(samples: ShortArray, offset: Int): Int {
        advance()
        val frames = minOf((samples.size - offset) / channels, room - (heard.size - played.toInt()))
        repeat(frames) { heard.add(samples[offset + it * channels]) }
        return frames * channels
    }

    @Synchronized
    override fun flush() {
        while (heard.size > played.toInt()) heard.removeAt(heard.size - 1)
        played = heard.size.toDouble()
    }

    override val writtenFrames: Long @Synchronized get() = heard.size.toLong()
    @Synchronized override fun playedFrames(): Long { advance(); return played.toLong() }

    override fun close() = Unit

    /** Loudest sample in the last 3 ms played. */
    @Synchronized
    fun loudness(): Int {
        val now = playedFrames().toInt()
        return heard.subList((now - rate * 3 / 1000).coerceAtLeast(0), now).maxOfOrNull { abs(it.toInt()) } ?: 0
    }
}

class PreviewPlayerTest {

    private lateinit var output: SilentOutput

    private fun open(file: java.io.File) = PreviewPlayer(file, readMediaInfo(file)) { rate, channels ->
        SilentOutput(rate, channels).also { output = it }
    }

    private fun waitUntil(what: String, seconds: Double = 5.0, condition: () -> Boolean) {
        val end = System.nanoTime() + (seconds * 1e9).toLong()
        while (!condition()) {
            assertTrue(System.nanoTime() < end, "Timed out waiting for $what")
            Thread.sleep(1)
        }
    }

    private fun VideoFrame.isWhite() = pixels[pixels.size / 2 + width * 2].toInt() and 0xFF > 128

    @Test
    fun `flashes and beeps stay together while pitch and tempo change`() {
        open(TestMedia.flashAndBeep).use { player ->
            val flashes = mutableListOf<Long>()
            val beeps = mutableListOf<Long>()
            var white = false
            var loudAt = 0L
            val changes = mapOf(
                1_300_000L to Edit(4f, 1.5f), 3_100_000L to Edit(-3f, 0.7f),
                4_500_000L to Edit(0f, 1f), 5_050_000L to Edit(0f, 2f)
            )
            player.play()
            val start = System.nanoTime()
            while (player.isPlaying) {
                val now = System.nanoTime()
                assertTrue(now - start < 20e9, "Playing did not end")
                changes.entries.lastOrNull { it.key <= player.positionUs() }?.let { player.edit = it.value }
                player.takeFrame()?.let {
                    if (it.isWhite() && !white) flashes += now
                    white = it.isWhite()
                }
                if (output.loudness() > 8_000) {
                    if (now - loudAt > 60e6) beeps += now
                    loudAt = now
                }
                Thread.sleep(1)
            }
            assertEquals(9, flashes.size, "flashes")
            assertEquals(9, beeps.size, "beeps")
            val apart = flashes.zip(beeps) { flash, beep -> (flash - beep) / 1e6 }
            println("Flash after beep, in ms: " + apart.joinToString { "%.0f".format(it) })
            println("Skipped frames: ${player.skippedFrames}")
            // Broadcasters accept sound up to 45 ms early and 125 ms late
            apart.forEach { assertTrue(it in -60.0..60.0, "Flash and beep were $it ms apart") }
        }
    }

    @Test
    fun `a new tempo is heard soon`() {
        open(TestMedia.flashAndBeep).use { player ->
            player.play()
            waitUntil("playing") { player.positionUs() > 500_000 }
            player.edit = Edit(0f, 2f)
            val changed = System.nanoTime()
            // Twice the speed shows as the position pulling ahead of the clock on the wall
            val from = player.positionUs()
            waitUntil("the new tempo") {
                player.positionUs() - from > (System.nanoTime() - changed) / 1000 + 20_000
            }
            val delay = (System.nanoTime() - changed) / 1e6 - 20
            println("New tempo heard after %.0f ms".format(delay))
            assertTrue(delay < 250, "took $delay ms")
        }
    }

    @Test
    fun `seeking lands on the right picture and position`() {
        open(TestMedia.flashAndBeep).use { player ->
            listOf(5_100_000L to true, 2_500_000L to false, 7_000_000L to true, 0L to true).forEach { (time, white) ->
                player.takeFrame()
                player.seekTo(time)
                assertEquals(time, player.positionUs())
                var frame: VideoFrame? = null
                waitUntil("a picture at $time") {
                    player.takeFrame()?.let { frame = it }
                    frame?.let { it.timeUs in time - 1_000..time + 34_000 } == true
                }
                assertEquals(white, assertNotNull(frame).isWhite(), "picture at $time")
            }
            assertFalse(player.isPlaying)
        }
    }

    @Test
    fun `pausing holds the position and playing continues from it`() {
        open(TestMedia.flashAndBeep).use { player ->
            player.play()
            waitUntil("playing") { player.positionUs() > 400_000 }
            player.pause()
            Thread.sleep(50)
            val held = player.positionUs()
            Thread.sleep(200)
            assertEquals(held, player.positionUs())
            player.play()
            waitUntil("playing again") { player.positionUs() > held + 100_000 }
        }
    }

    @Test
    fun `playing again at the end starts over`() {
        open(TestMedia.flashAndBeep).use { player ->
            player.seekTo(8_700_000)
            player.play()
            waitUntil("the end") { !player.isPlaying }
            player.play()
            waitUntil("the start") { player.positionUs() in 1..1_000_000 }
        }
    }

    @Test
    fun `portrait phone video is turned upright`() {
        val sideways = TestMedia.make(
            "sideways.mp4", "-f", "lavfi", "-i", "testsrc=s=320x180:d=1", "-f", "lavfi", "-i", "sine=d=1",
            "-c:v", "mpeg4", "-c:a", "aac"
        )
        val phone = TestMedia.make("phone.mp4", "-display_rotation", "-90", "-i", sideways.path, "-c", "copy")
        assertEquals(90, readMediaInfo(phone).picture?.rotation)
        assertEquals(0, readMediaInfo(sideways).picture?.rotation)
    }

    @Test
    fun `sound that starts late stays in step`() {
        val video = TestMedia.make(
            "late.mp4", "-f", "lavfi", "-i", "testsrc=s=320x180:d=3",
            "-itsoffset", "1", "-f", "lavfi", "-i", "sine=d=1", "-c:v", "mpeg4", "-c:a", "aac"
        )
        open(video).use { player ->
            player.play()
            waitUntil("sound") { output.loudness() > 1_000 }
            assertEquals(1_000_000.0, player.positionUs().toDouble(), 60_000.0)
            waitUntil("the end, after the sound has finished") { !player.isPlaying }
            assertEquals(3_000_000.0, player.positionUs().toDouble(), 60_000.0)
        }
    }

    @Test
    fun `large video is shown smaller, and sound at an unusual rate is converted`() {
        val file = TestMedia.make(
            "large.mkv", "-f", "lavfi", "-i", "testsrc=s=3840x2160:d=0.2", "-f", "lavfi", "-i", "sine=r=22050:d=0.2",
            "-c:v", "mpeg4", "-c:a", "pcm_s16le"
        )
        val info = readMediaInfo(file)
        assertEquals(1280, info.picture?.width)
        assertEquals(720, info.picture?.height)
        assertEquals(48_000, info.soundRate)
    }

    @Test
    fun `audio file plays without a picture`() {
        val file = TestMedia.make("tone.m4a", "-f", "lavfi", "-i", "sine=d=1", "-c:a", "aac")
        assertNull(readMediaInfo(file).picture)
        open(file).use { player ->
            player.play()
            waitUntil("the end") { !player.isPlaying }
            assertNull(player.error)
        }
    }

    @Test
    fun `files that cannot be edited are refused with a reason`() {
        val silent = TestMedia.make("silent.mp4", "-f", "lavfi", "-i", "testsrc=d=1", "-c:v", "mpeg4")
        assertEquals("File contains no audio track", assertFailsWith<IOException> { readMediaInfo(silent) }.message)
        val text = kotlin.io.path.createTempFile(suffix = ".mp4").toFile().apply { writeText("not a video") }
        assertEquals("Could not read file", assertFailsWith<IOException> { readMediaInfo(text) }.message)
        text.delete()
    }

    @Test
    fun `file names in any language can be opened`() {
        val copy = java.io.File(TestMedia.flashAndBeep.parentFile, "chanson é 歌.mp4")
        TestMedia.flashAndBeep.copyTo(copy, overwrite = true)
        assertNotNull(readMediaInfo(copy).picture)
        copy.delete()
    }
}
