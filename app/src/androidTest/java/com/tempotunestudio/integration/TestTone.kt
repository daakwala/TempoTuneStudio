package com.tempotunestudio.integration

import androidx.test.platform.app.InstrumentationRegistry
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI
import kotlin.math.sin

/** A 440 Hz tone as 16-bit mono WAV, so the test needs no download. */
internal fun writeTone(file: File, seconds: Int) {
    val rate = 44_100
    val dataSize = rate * seconds * 2
    val wav = ByteBuffer.allocate(44 + dataSize).order(ByteOrder.LITTLE_ENDIAN)
    wav.put("RIFF".toByteArray()).putInt(36 + dataSize).put("WAVEfmt ".toByteArray())
    wav.putInt(16).putShort(1).putShort(1).putInt(rate).putInt(rate * 2)
    wav.putShort(2).putShort(16).put("data".toByteArray()).putInt(dataSize)
    repeat(rate * seconds) { i ->
        wav.putShort((sin(2 * PI * 440 * i / rate) * 8000).toInt().toShort())
    }
    file.writeBytes(wav.array())
}

/** Copies a 10 s video with a 440 Hz tone, so that a test can be sure it has sound. */
internal fun writeToneVideo(file: File) {
    InstrumentationRegistry.getInstrumentation().context.assets.open("tone_video.mp4").use { input ->
        file.outputStream().use { input.copyTo(it) }
    }
}
