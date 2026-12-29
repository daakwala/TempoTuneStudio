using FFmpeg.AutoGen;
using static FFmpeg.AutoGen.ffmpeg;

namespace TempoTuneStudio.Desktop;

/// <summary>What kind of file an export produces.</summary>
public enum ExportFormat
{
    /// <summary>An MP4 file.</summary>
    Video,

    /// <summary>Only the sound, as AAC in an M4A file.</summary>
    Sound
}

/// <param name="PictureEncoder">What compressed the pictures again, or null if they are unchanged.</param>
public sealed record ExportResult(string? PictureEncoder);

/// <summary>
/// Saves a file with its pitch and tempo changed. The sound goes through the same code as in the
/// preview. The pictures normally keep their quality, because only their timing changes.
/// </summary>
public static class Exporter
{
    /// <summary>
    /// Runs an export to the end. The target only appears, or is only replaced, once everything has
    /// gone well. Progress is from 0 to 1.
    /// </summary>
    public static ExportResult Run(
        string source, MediaInfo info, Edit edit, ExportFormat format, string target,
        Action<double>? progress = null, CancellationToken cancel = default)
    {
        // Compared without case, because most Macs and PCs treat such names as the same file
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            throw new MediaException("Choose another name, so that the original file is kept.");
        }
        var partial = $"{target}.{Guid.NewGuid().ToString("N")[..8]}.part";
        try
        {
            var result = Write(source, info, edit, format, partial, progress, cancel);
            File.Move(partial, target, overwrite: true);
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new MediaException("The export could not be saved there. Try another folder.");
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    private static ExportResult Write(
        string source, MediaInfo info, Edit edit, ExportFormat format, string path,
        Action<double>? progress, CancellationToken cancel)
    {
        if (format == ExportFormat.Sound || info.Picture == null)
        {
            using var sound = new ExportFile(path, "ipod");
            sound.Add(new ExportedSound(sound, source, info, edit));
            sound.WriteAll(info.DurationUs / edit.Tempo, progress, cancel);
            return new ExportResult(PictureEncoder: null);
        }

        if (CopiedPictures.IsPossible(source, edit))
        {
            try
            {
                using var copy = new ExportFile(path, "mp4");
                copy.Add(new CopiedPictures(copy, source, edit));
                copy.Add(new ExportedSound(copy, source, info, edit));
                copy.WriteAll(info.DurationUs / edit.Tempo, progress, cancel);
                return new ExportResult(PictureEncoder: null);
            }
            catch (MediaException)
            {
                // Some files leave out timing that MP4 needs. Compressing them again adds it.
            }
        }

        using var file = new ExportFile(path, "mp4");
        var pictures = new EncodedPictures(file, source, edit);
        file.Add(pictures);
        file.Add(new ExportedSound(file, source, info, edit));
        file.WriteAll(info.DurationUs / edit.Tempo, progress, cancel);
        return new ExportResult(pictures.EncoderName);
    }
}

/// <summary>Part of a file being written: its sound or its pictures.</summary>
internal abstract class ExportTrack : IDisposable
{
    /// <summary>How far this track has been written, in microseconds of the new file.</summary>
    public abstract double PositionUs { get; }

    /// <summary>Writes a little more. Returns false at the end.</summary>
    public abstract bool WriteMore();

    public abstract void Dispose();
}

/// <summary>An MP4 or M4A file being written.</summary>
internal sealed unsafe class ExportFile : IDisposable
{
    private readonly List<ExportTrack> tracks = [];
    private AVFormatContext* format;

    public ExportFile(string path, string kind)
    {
        FFmpegLibraries.Load();
        fixed (AVFormatContext** f = &format) avformat_alloc_output_context2(f, null, kind, path);
        if (format == null) throw Failed();
        if (avio_open(&format->pb, path, AVIO_FLAG_WRITE) < 0)
        {
            Dispose();
            throw new MediaException("The export could not be saved there. Try another folder.");
        }
    }

    public static MediaException Failed() =>
        new("The export didn't finish. Try again, or try a different file.");

    public AVStream* NewStream()
    {
        var stream = avformat_new_stream(format, null);
        return stream != null ? stream : throw Failed();
    }

    public void Add(ExportTrack track) => tracks.Add(track);

    public void WriteAll(double lengthUs, Action<double>? progress, CancellationToken cancel)
    {
        AVDictionary* options = null;
        // Puts the index first, so that the file can start playing before all of it has arrived
        av_dict_set(&options, "movflags", "+faststart", 0);
        var started = avformat_write_header(format, &options);
        av_dict_free(&options);
        if (started < 0) throw Failed();

        var open = new List<ExportTrack>(tracks);
        while (open.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            // The one that is behind goes first, so that players find sound and pictures together
            var track = open.MinBy(t => t.PositionUs)!;
            if (!track.WriteMore()) open.Remove(track);
            else if (lengthUs > 0) progress?.Invoke(Math.Clamp(track.PositionUs / lengthUs, 0, 1));
        }
        if (av_write_trailer(format) < 0 || format->pb->error < 0) throw Failed();
    }

    /// <summary>Writes a packet whose times are in the given unit.</summary>
    public void Write(AVPacket* packet, AVStream* stream, AVRational unit)
    {
        av_packet_rescale_ts(packet, unit, stream->time_base);
        packet->stream_index = stream->index;
        packet->pos = -1;
        if (av_interleaved_write_frame(format, packet) < 0) throw Failed();
    }

    public void Dispose()
    {
        tracks.ForEach(t => t.Dispose());
        if (format == null) return;
        if (format->pb != null) avio_closep(&format->pb);
        avformat_free_context(format);
        format = null;
    }
}

/// <summary>Compresses frames of one kind and writes them.</summary>
internal sealed unsafe class TrackEncoder : IDisposable
{
    private readonly ExportFile file;
    private AVCodecContext* codec;
    private AVPacket* packet = av_packet_alloc();

    /// <param name="settings">An encoder that is ready to be opened. This object frees it.</param>
    private TrackEncoder(ExportFile file, AVCodecContext* settings)
    {
        this.file = file;
        codec = settings;
    }

    public AVCodecContext* Codec => codec;
    public AVStream* Stream { get; private set; }

    public delegate void Configure(AVCodecContext* codec);

    /// <summary>Returns null if this computer cannot use the encoder.</summary>
    public static TrackEncoder? Open(
        ExportFile file, string name, Configure configure, params (string Name, string Value)[] options)
    {
        var encoder = avcodec_find_encoder_by_name(name);
        if (encoder == null) return null;
        var result = new TrackEncoder(file, avcodec_alloc_context3(encoder));
        configure(result.codec);
        result.codec->flags |= AV_CODEC_FLAG_GLOBAL_HEADER;
        AVDictionary* extra = null;
        foreach (var (key, value) in options) av_dict_set(&extra, key, value, 0);
        var opened = avcodec_open2(result.codec, encoder, &extra);
        av_dict_free(&extra);
        if (opened < 0)
        {
            result.Dispose();
            return null;
        }
        result.Stream = file.NewStream();
        result.Stream->time_base = result.codec->time_base;
        result.Stream->sample_aspect_ratio = result.codec->sample_aspect_ratio;
        avcodec_parameters_from_context(result.Stream->codecpar, result.codec);
        return result;
    }

    /// <summary>Writes a frame, or everything still held back if it is null.</summary>
    public void Write(AVFrame* frame)
    {
        if (avcodec_send_frame(codec, frame) < 0) throw ExportFile.Failed();
        while (true)
        {
            var result = avcodec_receive_packet(codec, packet);
            if (result == AVERROR(EAGAIN) || result == AVERROR_EOF) return;
            if (result < 0) throw ExportFile.Failed();
            file.Write(packet, Stream, codec->time_base);
        }
    }

    public void Dispose()
    {
        fixed (AVPacket** p = &packet) av_packet_free(p);
        fixed (AVCodecContext** c = &codec) avcodec_free_context(c);
    }
}

/// <summary>The sound, changed exactly as in the preview and saved as AAC.</summary>
internal sealed unsafe class ExportedSound : ExportTrack
{
    private readonly MediaInfo info;
    private readonly SoundReader reader;
    private readonly SoundProcessor processor;
    private readonly TrackEncoder encoder;
    private readonly List<short> waiting = [];
    private AVFrame* frame = av_frame_alloc();
    private long writtenFrames;

    public ExportedSound(ExportFile file, string source, MediaInfo info, Edit edit)
    {
        this.info = info;
        reader = new SoundReader(source, info);
        reader.Seek(0);
        processor = new SoundProcessor(info.SoundRate, info.SoundChannels, edit);
        encoder = TrackEncoder.Open(file, "aac", codec =>
        {
            codec->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
            codec->sample_rate = info.SoundRate;
            codec->time_base = new AVRational { num = 1, den = info.SoundRate };
            codec->bit_rate = 128_000 * info.SoundChannels;
            av_channel_layout_default(&codec->ch_layout, info.SoundChannels);
            // The usual method, "twoloop", at times adds short bursts of distortion around drum beats
        }, ("aac_coder", "fast")) ?? throw ExportFile.Failed();
        frame->format = (int)AVSampleFormat.AV_SAMPLE_FMT_FLTP;
        frame->sample_rate = info.SoundRate;
        frame->nb_samples = encoder.Codec->frame_size;
        av_channel_layout_default(&frame->ch_layout, info.SoundChannels);
        if (av_frame_get_buffer(frame, 0) < 0) throw ExportFile.Failed();
    }

    public override double PositionUs => writtenFrames * 1_000_000.0 / info.SoundRate;

    public override bool WriteMore()
    {
        var samples = reader.Read();
        waiting.AddRange(samples != null ? processor.Process(samples) : processor.Finish());

        var size = encoder.Codec->frame_size * info.SoundChannels;
        var from = 0;
        for (; waiting.Count - from >= size; from += size) WriteFrame(from, size);
        if (samples == null && waiting.Count > from) WriteFrame(from, waiting.Count - from);
        waiting.RemoveRange(0, samples == null ? waiting.Count : from);
        if (samples == null) encoder.Write(null);
        return samples != null;
    }

    private void WriteFrame(int from, int count)
    {
        if (av_frame_make_writable(frame) < 0) throw ExportFile.Failed();
        var channels = info.SoundChannels;
        frame->nb_samples = count / channels;
        for (var channel = 0; channel < channels; channel++)
        {
            var output = (float*)frame->extended_data[channel];
            for (var i = 0; i < frame->nb_samples; i++)
            {
                output[i] = waiting[from + i * channels + channel] / 32768f;
            }
        }
        frame->pts = writtenFrames;
        writtenFrames += frame->nb_samples;
        encoder.Write(frame);
    }

    public override void Dispose()
    {
        fixed (AVFrame** f = &frame) av_frame_free(f);
        encoder.Dispose();
        reader.Dispose();
    }
}

/// <summary>The pictures as they are in the original, shown at a different pace.</summary>
internal sealed unsafe class CopiedPictures : ExportTrack
{
    // Above this, screens leave pictures out and some players stutter
    private const double MaxPicturesPerSecond = 61;

    private readonly ExportFile file;
    private readonly StreamDecoder source;
    private readonly AVStream* stream;
    private readonly AVRational unit;
    private readonly long start;
    private double positionUs;

    public CopiedPictures(ExportFile file, string path, Edit edit)
    {
        this.file = file;
        source = new StreamDecoder(path, AVMediaType.AVMEDIA_TYPE_VIDEO);
        var original = source.Stream;
        // Changing the unit of time changes the tempo without rounding any of the times
        AVRational changed;
        var percent = (long)Math.Round(edit.Tempo * 100);
        av_reduce(
            &changed.num, &changed.den, original->time_base.num * 100L, original->time_base.den * percent,
            int.MaxValue);
        unit = changed;
        start = av_rescale_q(source.StartUs, new AVRational { num = 1, den = 1_000_000 }, original->time_base);

        stream = file.NewStream();
        if (avcodec_parameters_copy(stream->codecpar, original->codecpar) < 0) throw ExportFile.Failed();
        // Apple's players only accept this name for HEVC. For the rest, MP4 has its own.
        stream->codecpar->codec_tag = original->codecpar->codec_id == AVCodecID.AV_CODEC_ID_HEVC
            ? 'h' | (uint)'v' << 8 | (uint)'c' << 16 | (uint)'1' << 24
            : 0;
        stream->time_base = unit;
        stream->sample_aspect_ratio = original->sample_aspect_ratio;
    }

    public override double PositionUs => positionUs;

    public static bool IsPossible(string path, Edit edit)
    {
        using var decoder = new StreamDecoder(path, AVMediaType.AVMEDIA_TYPE_VIDEO);
        var parameters = decoder.Stream->codecpar;
        if (parameters->codec_id is not (AVCodecID.AV_CODEC_ID_H264 or AVCodecID.AV_CODEC_ID_HEVC or
            AVCodecID.AV_CODEC_ID_AV1)) return false;
        // HDR would lose its brightness and colours if it were compressed again
        var hdr = parameters->color_trc is AVColorTransferCharacteristic.AVCOL_TRC_SMPTE2084 or
            AVColorTransferCharacteristic.AVCOL_TRC_ARIB_STD_B67;
        return hdr || decoder.PicturesPerSecond * edit.Tempo <= MaxPicturesPerSecond;
    }

    public override bool WriteMore()
    {
        var packet = source.NextPacket();
        if (packet == null) return false;
        if (packet->pts == AV_NOPTS_VALUE || packet->dts == AV_NOPTS_VALUE) throw ExportFile.Failed();
        packet->pts -= start;
        packet->dts -= start;
        positionUs = packet->dts * av_q2d(unit) * 1_000_000;
        file.Write(packet, stream, unit);
        return true;
    }

    public override void Dispose() => source.Dispose();
}

/// <summary>The pictures compressed again as H.264, at most 60 a second.</summary>
internal sealed unsafe class EncodedPictures : ExportTrack
{
    private const int MaxPicturesPerSecond = 60;
    private const int UnitsPerSecond = 90_000;

    private readonly Edit edit;
    private readonly StreamDecoder source;
    private readonly TrackEncoder encoder;
    private AVFrame* picture = av_frame_alloc();
    private SwsContext* converter;
    private double positionUs;
    private long lastSlot = -1;

    public EncodedPictures(ExportFile file, string path, Edit edit)
    {
        this.edit = edit;
        source = new StreamDecoder(path, AVMediaType.AVMEDIA_TYPE_VIDEO);
        var original = source.Stream->codecpar;
        var width = Math.Max(2, original->width & ~1);
        var height = Math.Max(2, original->height & ~1);
        var pace = Math.Clamp(source.PicturesPerSecond * edit.Tempo, 1, MaxPicturesPerSecond);

        (encoder, EncoderName) = OpenEncoder(file, codec =>
        {
            codec->width = width;
            codec->height = height;
            codec->pix_fmt = AVPixelFormat.AV_PIX_FMT_YUV420P;
            codec->time_base = new AVRational { num = 1, den = UnitsPerSecond };
            codec->framerate = av_d2q(pace, 1001000);
            codec->gop_size = (int)Math.Ceiling(pace * 2);
            codec->max_b_frames = 0;
            // High for H.264, since the pictures are being compressed a second time
            codec->bit_rate = (long)Math.Clamp(width * (double)height * pace * 0.15, 1_500_000, 80_000_000);
            codec->sample_aspect_ratio = av_guess_sample_aspect_ratio(source.Format, source.Stream, null);
            codec->color_range = AVColorRange.AVCOL_RANGE_MPEG;
            codec->color_primaries = original->color_primaries;
            codec->color_trc = original->color_trc;
            // Pictures stored as red, green and blue get FFmpeg's usual conversion
            codec->colorspace = original->color_space == AVColorSpace.AVCOL_SPC_RGB
                ? AVColorSpace.AVCOL_SPC_SMPTE170M
                : original->color_space;
        });
        CopyRotation(original, encoder.Stream->codecpar);

        picture->format = (int)AVPixelFormat.AV_PIX_FMT_YUV420P;
        picture->width = width;
        picture->height = height;
        if (av_frame_get_buffer(picture, 0) < 0) throw ExportFile.Failed();
    }

    public string EncoderName { get; }
    public override double PositionUs => positionUs;

    /// <summary>The system's own encoder comes first: it is fast, and licensed with the system.</summary>
    private static (TrackEncoder, string) OpenEncoder(ExportFile file, TrackEncoder.Configure configure)
    {
        if (OperatingSystem.IsMacOS() &&
            TrackEncoder.Open(file, "h264_videotoolbox", configure, ("allow_sw", "1")) is { } apple)
        {
            return (apple, "h264_videotoolbox");
        }
        if (OperatingSystem.IsWindows() && TrackEncoder.Open(file, "h264_mf", configure) is { } windows)
        {
            return (windows, "h264_mf");
        }
        var other = TrackEncoder.Open(file, "libopenh264", configure) ?? throw ExportFile.Failed();
        return (other, "libopenh264");
    }

    private static void CopyRotation(AVCodecParameters* from, AVCodecParameters* to)
    {
        var note = av_packet_side_data_get(
            from->coded_side_data, from->nb_coded_side_data, AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX);
        if (note == null) return;
        var copy = av_packet_side_data_new(
            &to->coded_side_data, &to->nb_coded_side_data, note->type, note->size, 0);
        if (copy == null) throw ExportFile.Failed();
        Buffer.MemoryCopy(note->data, copy->data, copy->size, note->size);
    }

    public override bool WriteMore()
    {
        var decoded = source.Next();
        if (decoded == null)
        {
            encoder.Write(null);
            return false;
        }
        var timeUs = source.TimeUs(decoded) / (double)edit.Tempo;
        if (timeUs < 0) return true;
        positionUs = timeUs;
        // At most one picture for each sixtieth of a second
        var slot = (long)Math.Round(timeUs * MaxPicturesPerSecond / 1_000_000);
        if (slot <= lastSlot) return true;
        lastSlot = slot;

        Convert(decoded);
        picture->pts = (long)Math.Round(timeUs * UnitsPerSecond / 1_000_000);
        encoder.Write(picture);
        return true;
    }

    private void Convert(AVFrame* decoded)
    {
        if (av_frame_make_writable(picture) < 0) throw ExportFile.Failed();
        converter = sws_getCachedContext(
            converter, decoded->width, decoded->height, (AVPixelFormat)decoded->format,
            picture->width, picture->height, AVPixelFormat.AV_PIX_FMT_YUV420P, (int)SwsFlags.SWS_BICUBIC,
            null, null, null);
        if (converter == null) throw ExportFile.Failed();
        var matrix = *(int_array4*)sws_getCoefficients(SWS_CS_DEFAULT);
        var fullRange = decoded->color_range == AVColorRange.AVCOL_RANGE_JPEG ? 1 : 0;
        sws_setColorspaceDetails(converter, matrix, fullRange, matrix, 0, 0, 1 << 16, 1 << 16);
        sws_scale(
            converter, decoded->data, decoded->linesize, 0, decoded->height, picture->data, picture->linesize);
    }

    public override void Dispose()
    {
        sws_freeContext(converter);
        converter = null;
        fixed (AVFrame** p = &picture) av_frame_free(p);
        encoder.Dispose();
        source.Dispose();
    }
}
