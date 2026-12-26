package com.tempotunestudio.desktop

import org.bytedeco.ffmpeg.avcodec.AVCodecContext
import org.bytedeco.ffmpeg.avcodec.AVPacket
import org.bytedeco.ffmpeg.avformat.AVFormatContext
import org.bytedeco.ffmpeg.avformat.AVStream
import org.bytedeco.ffmpeg.avutil.AVChannelLayout
import org.bytedeco.ffmpeg.avutil.AVDictionary
import org.bytedeco.ffmpeg.avutil.AVFrame
import org.bytedeco.ffmpeg.avutil.AVRational
import org.bytedeco.ffmpeg.global.avcodec.*
import org.bytedeco.ffmpeg.global.avformat.*
import org.bytedeco.ffmpeg.global.avutil.*
import org.bytedeco.ffmpeg.global.swresample.*
import org.bytedeco.ffmpeg.global.swscale.*
import org.bytedeco.ffmpeg.swresample.SwrContext
import org.bytedeco.ffmpeg.swscale.SwsContext
import org.bytedeco.javacpp.BytePointer
import org.bytedeco.javacpp.DoublePointer
import org.bytedeco.javacpp.IntPointer
import org.bytedeco.javacpp.PointerPointer
import org.bytedeco.javacpp.ShortPointer
import java.io.File
import java.io.IOException
import kotlin.math.roundToInt

/** What the preview needs to know about a file before playing it. Times are in microseconds. */
data class MediaInfo(
    val durationUs: Long,
    val soundRate: Int,
    val soundChannels: Int,
    /** Null for a file with sound only. */
    val picture: PictureInfo?
)

/**
 * [width] and [height] are the size used for the preview. [shape] is the true width divided by
 * height before turning, and [rotation] how far clockwise to turn it, in degrees.
 */
data class PictureInfo(val width: Int, val height: Int, val shape: Float, val rotation: Int)

/** A piece of sound, with interleaved samples. */
class SoundChunk(val timeUs: Long, val samples: ShortArray)

/** One picture as BGRA pixels. */
class VideoFrame(val timeUs: Long, val width: Int, val height: Int, val pixels: ByteArray)

/** Reads what the file holds. Throws an [IOException] with a message for the user. */
fun readMediaInfo(file: File): MediaInfo {
    av_log_set_level(AV_LOG_ERROR)
    StreamDecoder(file, AVMEDIA_TYPE_AUDIO).use { sound ->
        val parameters = sound.stream.codecpar()
        val info = MediaInfo(
            durationUs = sound.durationUs,
            // Speakers reliably accept these two rates; anything else is converted
            soundRate = parameters.sample_rate().takeIf { it == 44_100 || it == 48_000 } ?: 48_000,
            soundChannels = parameters.ch_layout().nb_channels().coerceIn(1, 2),
            picture = null
        )
        if (!sound.hasMovingPicture()) return info
        return StreamDecoder(file, AVMEDIA_TYPE_VIDEO).use { info.copy(picture = pictureInfo(it)) }
    }
}

private fun pictureInfo(decoder: StreamDecoder): PictureInfo {
    val width = decoder.stream.codecpar().width()
    val height = decoder.stream.codecpar().height()
    // Large pictures are shown smaller. The export does not depend on this.
    val scale = minOf(1.0, MAX_LONG_SIDE.toDouble() / maxOf(width, height))
    val pixel = av_guess_sample_aspect_ratio(decoder.format, decoder.stream, null)
    val pixelShape = if (pixel.num() > 0 && pixel.den() > 0) av_q2d(pixel) else 1.0
    return PictureInfo(
        width = (width * scale / 2).roundToInt() * 2,
        height = (height * scale / 2).roundToInt() * 2,
        shape = (width * pixelShape / height).toFloat(),
        rotation = rotationOf(decoder.stream)
    )
}

/** Phones record portrait video sideways, with a note on how to turn it. */
private fun rotationOf(stream: AVStream): Int {
    val parameters = stream.codecpar()
    val matrix = av_packet_side_data_get(
        parameters.coded_side_data(), parameters.nb_coded_side_data(), AV_PKT_DATA_DISPLAYMATRIX
    )
    if (matrix == null || matrix.isNull) return 0
    val anticlockwise = av_display_rotation_get(IntPointer(matrix.data()))
    if (anticlockwise.isNaN()) return 0
    return Math.floorMod(-(anticlockwise / 90).roundToInt() * 90, 360)
}

private const val MAX_LONG_SIDE = 1280

/** Decodes one kind of track from any position. Use from one thread. */
private class StreamDecoder(file: File, type: Int) : AutoCloseable {

    val format: AVFormatContext = AVFormatContext(null)
    val stream: AVStream
    private val codec: AVCodecContext
    private val packet: AVPacket
    private val frame: AVFrame
    private val streamIndex: Int
    private val startUs: Long
    private var endOfFile = false

    init {
        // Names are UTF-8 for FFmpeg on every system
        val path = BytePointer(file.absolutePath, Charsets.UTF_8.name())
        if (avformat_open_input(format, path, null, null as AVDictionary?) < 0) throw unreadable()
        try {
            if (avformat_find_stream_info(format, null as PointerPointer<*>?) < 0) throw unreadable()
            streamIndex = av_find_best_stream(format, type, -1, -1, null as PointerPointer<*>?, 0)
            if (streamIndex < 0) {
                throw if (type == AVMEDIA_TYPE_AUDIO && format.nb_streams() > 0) {
                    IOException("File contains no audio track")
                } else {
                    unreadable()
                }
            }
            stream = format.streams(streamIndex)
            val decoder = avcodec_find_decoder(stream.codecpar().codec_id())
            if (decoder == null || decoder.isNull) throw IOException("This file can't be played")
            codec = avcodec_alloc_context3(decoder)
            avcodec_parameters_to_context(codec, stream.codecpar())
            codec.pkt_timebase(stream.time_base())
            codec.thread_count(0)   // one for each processor core
            if (avcodec_open2(codec, decoder, null as AVDictionary?) < 0) {
                avcodec_free_context(codec)
                throw IOException("This file can't be played")
            }
        } catch (e: IOException) {
            avformat_close_input(format)
            throw e
        }
        startUs = format.start_time().takeIf { it != AV_NOPTS_VALUE } ?: 0
        packet = av_packet_alloc()
        frame = av_frame_alloc()
    }

    val durationUs: Long get() = format.duration().coerceAtLeast(0)

    /** False for cover art, which is a video track with a single picture. */
    fun hasMovingPicture(): Boolean = (0 until format.nb_streams()).map { format.streams(it) }.any {
        it.codecpar().codec_type() == AVMEDIA_TYPE_VIDEO &&
            it.disposition() and AV_DISPOSITION_ATTACHED_PIC == 0
    }

    /** Continues from a point at or before [timeUs] where decoding can start. */
    fun seek(timeUs: Long) {
        val target = av_rescale_q(timeUs + startUs, MICROSECONDS, stream.time_base())
        if (av_seek_frame(format, streamIndex, target, AVSEEK_FLAG_BACKWARD) < 0) {
            av_seek_frame(format, -1, startUs, AVSEEK_FLAG_BACKWARD)
        }
        avcodec_flush_buffers(codec)
        endOfFile = false
    }

    /** The next decoded frame, only valid until the next call, or null at the end. */
    fun next(): AVFrame? {
        while (true) {
            val result = avcodec_receive_frame(codec, frame)
            if (result >= 0) return frame
            if (result == AVERROR_EOF || endOfFile) return null
            sendPacket()
        }
    }

    private fun sendPacket() {
        while (true) {
            if (av_read_frame(format, packet) < 0) {
                endOfFile = true
                avcodec_send_packet(codec, null as AVPacket?)
                return
            }
            val wanted = packet.stream_index() == streamIndex
            // A damaged packet is skipped, as other players do
            val sent = wanted && avcodec_send_packet(codec, packet) >= 0
            av_packet_unref(packet)
            if (sent) return
        }
    }

    fun timeUs(frame: AVFrame): Long {
        val time = frame.best_effort_timestamp().takeIf { it != AV_NOPTS_VALUE } ?: return 0
        return av_rescale_q(time, stream.time_base(), MICROSECONDS) - startUs
    }

    private fun unreadable() = IOException("Could not read file")

    override fun close() {
        av_frame_free(frame)
        av_packet_free(packet)
        avcodec_free_context(codec)
        avformat_close_input(format)
    }

    private companion object {
        val MICROSECONDS: AVRational = av_make_q(1, 1_000_000)
    }
}

/** Reads the sound of a file as 16-bit samples, starting at any position. */
class SoundReader(file: File, private val info: MediaInfo) : AutoCloseable {

    private val decoder = StreamDecoder(file, AVMEDIA_TYPE_AUDIO)
    private val outLayout = AVChannelLayout().also { av_channel_layout_default(it, info.soundChannels) }
    private var converter: SwrContext? = null
    private var converterInput: List<Int>? = null
    private var skipUntilUs = 0L
    private var atStart = true

    fun seek(timeUs: Long) {
        // Compressed sound needs a moment to settle, so start early and cut the rest off
        decoder.seek((timeUs - 100_000).coerceAtLeast(0))
        skipUntilUs = timeUs
        atStart = true
    }

    /** The next piece of sound, or null at the end. */
    fun read(): SoundChunk? {
        while (true) {
            val frame = decoder.next() ?: return null
            val timeUs = decoder.timeUs(frame)
            val samples = convert(frame)
            if (!atStart) return SoundChunk(timeUs, samples)

            val early = ((skipUntilUs - timeUs) * info.soundRate / 1_000_000).coerceAtLeast(0)
            val skip = early * info.soundChannels
            if (skip >= samples.size) continue
            atStart = false
            return SoundChunk(maxOf(timeUs, skipUntilUs), samples.copyOfRange(skip.toInt(), samples.size))
        }
    }

    private fun convert(frame: AVFrame): ShortArray {
        val converter = converterFor(frame)
        val room = swr_get_out_samples(converter, frame.nb_samples())
        ShortPointer((room * info.soundChannels).toLong()).use { out ->
            val count = swr_convert(
                converter, PointerPointer<BytePointer>(1).put(BytePointer(out)), room,
                frame.extended_data(), frame.nb_samples()
            )
            return ShortArray(count.coerceAtLeast(0) * info.soundChannels).also { out.get(it) }
        }
    }

    /** Some files change their sound format part of the way through. */
    private fun converterFor(frame: AVFrame): SwrContext {
        val input = listOf(frame.format(), frame.sample_rate(), frame.ch_layout().nb_channels())
        converter?.takeIf { input == converterInput }?.let { return it }
        converter?.let { swr_free(it) }
        val created = SwrContext(null)
        swr_alloc_set_opts2(
            created, outLayout, AV_SAMPLE_FMT_S16, info.soundRate,
            frame.ch_layout(), frame.format(), frame.sample_rate(), 0, null
        )
        if (swr_init(created) < 0) throw IOException("This file can't be played")
        converterInput = input
        converter = created
        return created
    }

    override fun close() {
        converter?.let { swr_free(it) }
        decoder.close()
    }
}

/** Reads the pictures of a file, starting at any position. */
class PictureReader(file: File, private val picture: PictureInfo) : AutoCloseable {

    private val decoder = StreamDecoder(file, AVMEDIA_TYPE_VIDEO)
    private var converter: SwsContext? = null
    private val rowBytes = picture.width * 4
    private val pixels = BytePointer(av_malloc((rowBytes * picture.height + 64).toLong()))

    fun seek(timeUs: Long) = decoder.seek(timeUs)

    /**
     * The next picture, or null at the end. Pictures before [skipUntilUs] are decoded, which the
     * later ones depend on, but not converted or returned.
     */
    fun read(skipUntilUs: Long = 0): VideoFrame? {
        var frame = decoder.next() ?: return null
        while (decoder.timeUs(frame) < skipUntilUs) frame = decoder.next() ?: return null
        return convert(frame)
    }

    private fun convert(frame: AVFrame): VideoFrame {
        val converter = sws_getCachedContext(
            converter, frame.width(), frame.height(), frame.format(),
            picture.width, picture.height, AV_PIX_FMT_BGRA, SWS_BILINEAR,
            null, null, null as DoublePointer?
        )
        this.converter = converter
        // Without this, HD video gets the colours of standard definition
        val matrix = when (frame.colorspace()) {
            AVCOL_SPC_BT709 -> SWS_CS_ITU709
            AVCOL_SPC_BT2020_NCL, AVCOL_SPC_BT2020_CL -> SWS_CS_BT2020
            AVCOL_SPC_UNSPECIFIED -> if (frame.height() >= 720) SWS_CS_ITU709 else SWS_CS_DEFAULT
            else -> SWS_CS_DEFAULT
        }
        val fullRange = if (frame.color_range() == AVCOL_RANGE_JPEG) 1 else 0
        sws_setColorspaceDetails(
            converter, sws_getCoefficients(matrix), fullRange,
            sws_getCoefficients(SWS_CS_DEFAULT), 1, 0, 1 shl 16, 1 shl 16
        )
        sws_scale(
            converter, frame.data(), frame.linesize(), 0, frame.height(),
            PointerPointer<BytePointer>(4).put(0, pixels), IntPointer(rowBytes, 0, 0, 0)
        )
        val copy = ByteArray(rowBytes * picture.height)
        pixels.position(0).get(copy)
        return VideoFrame(decoder.timeUs(frame), picture.width, picture.height, copy)
    }

    override fun close() {
        converter?.let { sws_freeContext(it) }
        av_free(pixels)
        decoder.close()
    }
}
