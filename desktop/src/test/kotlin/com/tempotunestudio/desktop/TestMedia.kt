package com.tempotunestudio.desktop

import org.bytedeco.javacpp.Loader
import java.io.File

/** Makes short test files with the FFmpeg program that comes with the library. */
object TestMedia {
    private val ffmpeg: String by lazy { Loader.load(org.bytedeco.ffmpeg.ffmpeg::class.java) }
    private val folder: File by lazy {
        kotlin.io.path.createTempDirectory("tempotune-test").toFile().also { it.deleteOnExit() }
    }

    fun make(name: String, vararg arguments: String): File {
        val file = File(folder, name)
        val process = ProcessBuilder(ffmpeg, "-v", "error", "-y", *arguments, file.path)
            .redirectErrorStream(true).start()
        val output = process.inputStream.bufferedReader().readText()
        check(process.waitFor() == 0) { "FFmpeg could not make $name: $output" }
        file.deleteOnExit()
        return file
    }

    /** Once a second, a white flash and a beep start together and last a fifth of a second. */
    val flashAndBeep: File by lazy {
        make(
            "flash and beep.mp4",
            "-f", "lavfi", "-i", "color=black:s=320x180:r=30:d=9,drawbox=c=white:t=fill:enable='lt(mod(t,1),0.2)'",
            "-f", "lavfi", "-i", "aevalsrc='0.8*sin(2*PI*1000*t)*lt(mod(t,1),0.2)':s=44100:d=9",
            "-c:v", "mpeg4", "-q:v", "3", "-g", "45", "-c:a", "aac", "-pix_fmt", "yuv420p"
        )
    }
}
