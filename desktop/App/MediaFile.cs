using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using FFmpeg.AutoGen;
using static FFmpeg.AutoGen.ffmpeg;

namespace TempoTuneStudio.Desktop;

/// <summary>Something went wrong with a file or a device. The message is for the user.</summary>
public sealed class MediaException(string message) : Exception(message);

/// <summary>What the preview needs to know about a file. Times are in microseconds.</summary>
/// <param name="Picture">Null for a file with sound only.</param>
public sealed record MediaInfo(long DurationUs, int SoundRate, int SoundChannels, PictureInfo? Picture)
{
    /// <summary>Reads what the file holds. Throws a <see cref="MediaException"/> if it cannot be edited.</summary>
    public static unsafe MediaInfo Read(string path)
    {
        using var sound = new StreamDecoder(path, AVMediaType.AVMEDIA_TYPE_AUDIO);
        var parameters = sound.Stream->codecpar;
        var info = new MediaInfo(
            sound.DurationUs,
            // Speakers reliably accept these two rates; anything else is converted
            parameters->sample_rate is 44_100 or 48_000 ? parameters->sample_rate : 48_000,
            Math.Clamp(parameters->ch_layout.nb_channels, 1, 2),
            null);
        if (!sound.HasMovingPicture()) return info;
        using var picture = new StreamDecoder(path, AVMediaType.AVMEDIA_TYPE_VIDEO);
        return info with { Picture = PictureInfo.Read(picture) };
    }
}

/// <param name="Width">The width used for the preview, before turning.</param>
/// <param name="Height">The height used for the preview, before turning.</param>
/// <param name="Shape">The true width divided by the height, before turning.</param>
/// <param name="Rotation">How far clockwise to turn the picture, in degrees.</param>
public sealed record PictureInfo(int Width, int Height, double Shape, int Rotation)
{
    private const double MaxLongSide = 1280;

    internal static unsafe PictureInfo Read(StreamDecoder decoder)
    {
        var parameters = decoder.Stream->codecpar;
        var (width, height) = (parameters->width, parameters->height);
        if (width <= 0 || height <= 0) throw new MediaException("Could not read file");
        // Large pictures are shown smaller. The export does not depend on this.
        var scale = Math.Min(1, MaxLongSide / Math.Max(width, height));
        var pixel = av_guess_sample_aspect_ratio(decoder.Format, decoder.Stream, null);
        var pixelShape = pixel is { num: > 0, den: > 0 } ? (double)pixel.num / pixel.den : 1;
        return new PictureInfo(
            Math.Max(2, (int)Math.Round(width * scale / 2) * 2),
            Math.Max(2, (int)Math.Round(height * scale / 2) * 2),
            width * pixelShape / height,
            ReadRotation(parameters));
    }

    /// <summary>Phones record portrait video sideways, with a note on how to turn it.</summary>
    private static unsafe int ReadRotation(AVCodecParameters* parameters)
    {
        var note = av_packet_side_data_get(
            parameters->coded_side_data, parameters->nb_coded_side_data,
            AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX);
        if (note == null || note->size < 9 * sizeof(int)) return 0;
        var matrix = (int*)note->data;
        var clockwise = Math.Atan2(matrix[1], matrix[0]) * 180 / Math.PI;
        return ((int)Math.Round(clockwise / 90) * 90 + 360) % 360;
    }
}

/// <summary>A piece of sound, with interleaved samples.</summary>
internal readonly record struct SoundChunk(long TimeUs, short[] Samples);

/// <summary>One picture as BGRA pixels, without gaps between the rows.</summary>
public sealed record VideoFrame(long TimeUs, int Width, int Height, byte[] Pixels);

/// <summary>Finds FFmpeg's libraries, which the build puts in a folder beside the app.</summary>
internal static class FFmpegLibraries
{
    // Each one needs those before it
    private static readonly string[] Names =
        ["atomic", "winpthread", "drm", "va", "va-drm", "avutil", "swresample", "swscale", "avcodec", "avformat"];

    static FFmpegLibraries()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "ffmpeg");
        var files = Directory.GetFiles(folder);
        foreach (var name in Names)
        {
            var pattern = new Regex($@"^(lib)?{name}(-\d+)?\.(\d+\.)?(dll|dylib|so)(\.\d+)?$");
            var file = files.FirstOrDefault(f => pattern.IsMatch(Path.GetFileName(f)));
            // Those that this system does not have are not needed on it
            if (file != null) NativeLibrary.Load(file);
        }
        RootPath = folder;
        DynamicallyLoadedBindings.Initialize();
        av_log_set_level(AV_LOG_ERROR);
    }

    /// <summary>Does nothing after the first time.</summary>
    public static void Load()
    {
    }
}

/// <summary>Decodes one kind of track from any position. Use from one thread.</summary>
internal sealed unsafe class StreamDecoder : IDisposable
{
    private static readonly AVRational Microseconds = new() { num = 1, den = 1_000_000 };

    private readonly int streamIndex;
    private readonly long startUs;
    private AVFormatContext* format;
    private AVCodecContext* codec;
    private AVPacket* packet;
    private AVFrame* frame;
    private bool endOfFile;

    public StreamDecoder(string path, AVMediaType type)
    {
        FFmpegLibraries.Load();
        try
        {
            fixed (AVFormatContext** opened = &format)
            {
                if (avformat_open_input(opened, path, null, null) < 0) throw Unreadable();
            }
            if (avformat_find_stream_info(format, null) < 0) throw Unreadable();
            streamIndex = av_find_best_stream(format, type, -1, -1, null, 0);
            if (streamIndex < 0)
            {
                throw type == AVMediaType.AVMEDIA_TYPE_AUDIO && format->nb_streams > 0
                    ? new MediaException("File contains no audio track")
                    : Unreadable();
            }
            Stream = format->streams[streamIndex];
            var decoder = avcodec_find_decoder(Stream->codecpar->codec_id);
            if (decoder == null) throw CannotPlay();
            codec = avcodec_alloc_context3(decoder);
            avcodec_parameters_to_context(codec, Stream->codecpar);
            codec->pkt_timebase = Stream->time_base;
            codec->thread_count = 0; // one for each processor core
            if (avcodec_open2(codec, decoder, null) < 0) throw CannotPlay();
            startUs = format->start_time == AV_NOPTS_VALUE ? 0 : format->start_time;
            packet = av_packet_alloc();
            frame = av_frame_alloc();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public static MediaException CannotPlay() => new("This file can't be played");
    private static MediaException Unreadable() => new("Could not read file");

    public AVFormatContext* Format => format;
    public AVStream* Stream { get; }
    public long DurationUs => Math.Max(0, format->duration);

    /// <summary>The time in the file that counts as its beginning.</summary>
    public long StartUs => startUs;

    /// <summary>The average, since phones vary it. A usual value if the file does not say.</summary>
    public double PicturesPerSecond =>
        Stream->avg_frame_rate is { num: > 0, den: > 0 } rate ? av_q2d(rate) : 30;

    /// <summary>False for cover art, which is a video track with a single picture.</summary>
    public bool HasMovingPicture()
    {
        for (var i = 0; i < format->nb_streams; i++)
        {
            var stream = format->streams[i];
            if (stream->codecpar->codec_type == AVMediaType.AVMEDIA_TYPE_VIDEO &&
                (stream->disposition & AV_DISPOSITION_ATTACHED_PIC) == 0) return true;
        }
        return false;
    }

    /// <summary>Continues from a point at or before the time where decoding can start.</summary>
    public void Seek(long timeUs)
    {
        var target = av_rescale_q(timeUs + startUs, Microseconds, Stream->time_base);
        if (av_seek_frame(format, streamIndex, target, AVSEEK_FLAG_BACKWARD) < 0)
        {
            av_seek_frame(format, -1, startUs, AVSEEK_FLAG_BACKWARD);
        }
        avcodec_flush_buffers(codec);
        endOfFile = false;
    }

    /// <summary>The next decoded frame, only valid until the next call, or null at the end.</summary>
    public AVFrame* Next()
    {
        while (true)
        {
            var result = avcodec_receive_frame(codec, frame);
            if (result >= 0) return frame;
            if (result == AVERROR_EOF || endOfFile) return null;
            SendPacket();
        }
    }

    /// <summary>The next packet as it is in the file, only valid until the next call, or null.</summary>
    public AVPacket* NextPacket()
    {
        do
        {
            av_packet_unref(packet);
            if (av_read_frame(format, packet) < 0) return null;
        } while (packet->stream_index != streamIndex);
        return packet;
    }

    private void SendPacket()
    {
        while (true)
        {
            if (av_read_frame(format, packet) < 0)
            {
                endOfFile = true;
                avcodec_send_packet(codec, null);
                return;
            }
            // A damaged packet is skipped, as other players do
            var sent = packet->stream_index == streamIndex && avcodec_send_packet(codec, packet) >= 0;
            av_packet_unref(packet);
            if (sent) return;
        }
    }

    public long TimeUs(AVFrame* decoded) => decoded->best_effort_timestamp == AV_NOPTS_VALUE
        ? 0
        : av_rescale_q(decoded->best_effort_timestamp, Stream->time_base, Microseconds) - startUs;

    public void Dispose()
    {
        fixed (AVFrame** f = &frame) av_frame_free(f);
        fixed (AVPacket** p = &packet) av_packet_free(p);
        fixed (AVCodecContext** c = &codec) avcodec_free_context(c);
        fixed (AVFormatContext** f = &format) avformat_close_input(f);
    }
}

/// <summary>Reads the sound of a file as 16-bit samples, starting at any position.</summary>
public sealed unsafe class SoundReader(string path, MediaInfo info) : IDisposable
{
    private readonly StreamDecoder decoder = new(path, AVMediaType.AVMEDIA_TYPE_AUDIO);
    private SwrContext* converter;
    private (int Format, int Rate, int Channels) converterInput;
    private const long MaxGapUs = 40_000;

    private SoundChunk? heldBack; // comes after the silence that is being given out
    private long positionUs;
    private long skipUntilUs;
    private bool atStart = true;

    public void Seek(long timeUs)
    {
        // Compressed sound needs a moment to settle, so start early and cut the rest off
        decoder.Seek(Math.Max(0, timeUs - 100_000));
        skipUntilUs = positionUs = timeUs;
        heldBack = null;
        atStart = true;
    }

    /// <summary>
    /// The next piece of sound, or null at the end. Holes are filled with silence, also one at the
    /// start, so the pieces follow on from each other and stay in step with the pictures.
    /// </summary>
    public short[]? Read()
    {
        if (heldBack == null && Decode() is { } decoded) heldBack = decoded;
        if (heldBack is not { } chunk) return null;

        short[] samples;
        var gapUs = chunk.TimeUs - positionUs;
        if (gapUs > MaxGapUs)
        {
            samples = new short[Math.Min(gapUs, 1_000_000) * info.SoundRate / 1_000_000 * info.SoundChannels];
        }
        else
        {
            samples = chunk.Samples;
            heldBack = null;
        }
        positionUs += samples.Length / info.SoundChannels * 1_000_000L / info.SoundRate;
        return samples;
    }

    private SoundChunk? Decode()
    {
        while (true)
        {
            var frame = decoder.Next();
            if (frame == null) return null;
            var timeUs = decoder.TimeUs(frame);
            var samples = Convert(frame);
            if (!atStart) return new SoundChunk(timeUs, samples);

            var early = Math.Max(0, (skipUntilUs - timeUs) * info.SoundRate / 1_000_000);
            var skip = early * info.SoundChannels;
            if (skip >= samples.Length) continue;
            atStart = false;
            return new SoundChunk(Math.Max(timeUs, skipUntilUs), samples[(int)skip..]);
        }
    }

    private short[] Convert(AVFrame* frame)
    {
        PrepareConverter(frame);
        var room = swr_get_out_samples(converter, frame->nb_samples);
        var samples = new short[Math.Max(0, room) * info.SoundChannels];
        int count;
        fixed (short* start = samples)
        {
            var output = (byte*)start;
            count = swr_convert(converter, &output, room, frame->extended_data, frame->nb_samples);
        }
        Array.Resize(ref samples, Math.Max(0, count) * info.SoundChannels);
        return samples;
    }

    /// <summary>Some files change their sound format part of the way through.</summary>
    private void PrepareConverter(AVFrame* frame)
    {
        var input = (frame->format, frame->sample_rate, frame->ch_layout.nb_channels);
        if (converter != null && input == converterInput) return;
        AVChannelLayout layout;
        av_channel_layout_default(&layout, info.SoundChannels);
        fixed (SwrContext** c = &converter)
        {
            swr_free(c);
            swr_alloc_set_opts2(
                c, &layout, AVSampleFormat.AV_SAMPLE_FMT_S16, info.SoundRate,
                &frame->ch_layout, (AVSampleFormat)frame->format, frame->sample_rate, 0, null);
        }
        if (converter == null || swr_init(converter) < 0) throw StreamDecoder.CannotPlay();
        converterInput = input;
    }

    public void Dispose()
    {
        fixed (SwrContext** c = &converter) swr_free(c);
        decoder.Dispose();
    }
}

/// <summary>Reads the pictures of a file, starting at any position.</summary>
public sealed unsafe class PictureReader(string path, PictureInfo picture) : IDisposable
{
    private readonly StreamDecoder decoder = new(path, AVMediaType.AVMEDIA_TYPE_VIDEO);
    private readonly ConcurrentBag<byte[]> spare = [];
    private SwsContext* converter;

    public void Seek(long timeUs) => decoder.Seek(timeUs);

    /// <summary>
    /// The next picture, or null at the end. Pictures before the given time are decoded, which
    /// the later ones depend on, but not converted or returned.
    /// </summary>
    public VideoFrame? Read(long skipUntilUs = 0)
    {
        while (true)
        {
            var frame = decoder.Next();
            if (frame == null) return null;
            if (decoder.TimeUs(frame) >= skipUntilUs) return Convert(frame);
        }
    }

    /// <summary>Lets the memory of a picture be used again. Can be called from any thread.</summary>
    public void Recycle(VideoFrame frame) => spare.Add(frame.Pixels);

    private VideoFrame Convert(AVFrame* frame)
    {
        converter = sws_getCachedContext(
            converter, frame->width, frame->height, (AVPixelFormat)frame->format,
            picture.Width, picture.Height, AVPixelFormat.AV_PIX_FMT_BGRA, (int)SwsFlags.SWS_BILINEAR,
            null, null, null);
        if (converter == null) throw StreamDecoder.CannotPlay();
        // Without this, HD video gets the colours of standard definition
        var matrix = frame->colorspace switch
        {
            AVColorSpace.AVCOL_SPC_BT709 => SWS_CS_ITU709,
            AVColorSpace.AVCOL_SPC_BT2020_NCL or AVColorSpace.AVCOL_SPC_BT2020_CL => SWS_CS_BT2020,
            AVColorSpace.AVCOL_SPC_UNSPECIFIED when frame->height >= 720 => SWS_CS_ITU709,
            _ => SWS_CS_DEFAULT
        };
        var fullRange = frame->color_range == AVColorRange.AVCOL_RANGE_JPEG ? 1 : 0;
        sws_setColorspaceDetails(
            converter, *(int_array4*)sws_getCoefficients(matrix), fullRange,
            *(int_array4*)sws_getCoefficients(SWS_CS_DEFAULT), 1, 0, 1 << 16, 1 << 16);

        var rowBytes = picture.Width * 4;
        if (!spare.TryTake(out var pixels)) pixels = new byte[rowBytes * picture.Height];
        fixed (byte* start = pixels)
        {
            var target = new byte*[] { start, null, null, null };
            sws_scale(converter, frame->data, frame->linesize, 0, frame->height, target, [rowBytes, 0, 0, 0]);
        }
        return new VideoFrame(decoder.TimeUs(frame), picture.Width, picture.Height, pixels);
    }

    public void Dispose()
    {
        sws_freeContext(converter);
        decoder.Dispose();
    }
}
