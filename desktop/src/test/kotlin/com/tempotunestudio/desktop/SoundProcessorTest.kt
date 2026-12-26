package com.tempotunestudio.desktop

import kotlin.math.PI
import kotlin.math.pow
import kotlin.math.sin
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals

class SoundProcessorTest {

    private val rate = 48_000
    private val tone = ShortArray(rate * 4) { (12_000 * sin(2 * PI * 440 * it / rate)).toInt().toShort() }

    private fun process(edit: Edit, chunk: Int): ShortArray {
        val processor = SoundProcessor(rate, 1, edit)
        val parts = tone.asList().chunked(chunk).map { processor.process(it.toShortArray()) }
        return (parts + processor.finish()).flatMap { it.asList() }.toShortArray()
    }

    private fun frequency(samples: ShortArray): Double {
        val middle = samples.copyOfRange(samples.size / 4, samples.size * 3 / 4)
        val rises = (1 until middle.size).count { middle[it - 1] < 0 && middle[it] >= 0 }
        return rises * rate.toDouble() / middle.size
    }

    @Test
    fun `pitch and tempo change independently`() {
        listOf(Edit(5f, 1f), Edit(-2f, 0.85f), Edit(3f, 1.25f), Edit(0f, 0.5f), Edit(12f, 2f)).forEach {
            val result = process(it, 1024)
            assertEquals(4.0 / it.tempo, result.size.toDouble() / rate, 0.01, "length of $it")
            assertEquals(440 * 2.0.pow(it.pitch / 12.0), frequency(result), 2.0, "pitch of $it")
        }
    }

    @Test
    fun `sound is the same however it is cut up`() {
        val edit = Edit(-2f, 0.85f)
        assertContentEquals(process(edit, tone.size), process(edit, 1024))
    }

    @Test
    fun `unedited sound is untouched`() = assertContentEquals(tone, process(Edit(), 1024))
}
