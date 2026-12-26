using System.Diagnostics;
using SDL;
using static SDL.SDL3;

namespace TempoTuneStudio.Desktop;

/// <summary>Where the preview's sound goes. Safe to use from several threads.</summary>
public interface ISoundOutput : IDisposable
{
    void Start();
    void Stop();

    /// <summary>Queues as many samples as fit without waiting, and returns how many.</summary>
    int Write(ReadOnlySpan<short> samples);

    /// <summary>Throws away queued sound. Call while stopped.</summary>
    void Flush();

    /// <summary>Frames accepted so far, less those thrown away by <see cref="Flush"/>.</summary>
    long WrittenFrames { get; }

    /// <summary>How many of <see cref="WrittenFrames"/> have been heard.</summary>
    long PlayedFrames { get; }
}

/// <summary>The computer's speakers or headphones, following the system's choice of device.</summary>
public sealed unsafe class SpeakerOutput : ISoundOutput
{
    // A new pitch or tempo is only heard once the queue has played out. The Android preview
    // queues 100 to 150 ms in all for the same reason.
    private const int QueueMs = 90;

    private readonly Lock gate = new();
    private readonly int rate;
    private readonly int channels;
    private readonly SDL_AudioStream* stream;
    private readonly int deviceFrames;

    // SDL takes sound in blocks. The time since the last one tells how much of it has played.
    private long written;
    private long taken;
    private long takenAt;
    private long lastPlayed;
    private bool running;

    public SpeakerOutput(int rate, int channels)
    {
        this.rate = rate;
        this.channels = channels;
        // Ask for blocks of 10 ms. The system may choose otherwise, which is read back below.
        SDL_SetHint(SDL_HINT_AUDIO_DEVICE_SAMPLE_FRAMES, $"{rate / 100}");
        if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO)) throw Failed();
        var spec = new SDL_AudioSpec
        {
            format = SDL_AudioFormat.SDL_AUDIO_S16LE, channels = channels, freq = rate
        };
        stream = SDL_OpenAudioDeviceStream(SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &spec, null, 0);
        if (stream == null)
        {
            var error = Failed();
            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
            throw error;
        }
        SDL_AudioSpec device;
        int frames;
        var known = SDL_GetAudioDeviceFormat(SDL_GetAudioStreamDevice(stream), &device, &frames);
        deviceFrames = known && device.freq > 0 ? (int)((long)frames * rate / device.freq) : rate / 100;
    }

    private static MediaException Failed() => new($"Could not open the speakers: {SDL_GetError()}");

    public void Start()
    {
        lock (gate)
        {
            SDL_ResumeAudioStreamDevice(stream);
            running = true;
            takenAt = Stopwatch.GetTimestamp();
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            _ = Played();
            SDL_PauseAudioStreamDevice(stream);
            running = false;
        }
    }

    public int Write(ReadOnlySpan<short> samples)
    {
        lock (gate)
        {
            var room = rate * QueueMs / 1000 - QueuedFrames();
            var frames = Math.Min(samples.Length / channels, room);
            if (frames <= 0) return 0;
            fixed (short* data = samples)
            {
                var bytes = frames * channels * sizeof(short);
                if (!SDL_PutAudioStreamData(stream, (IntPtr)data, bytes)) throw Failed();
            }
            written += frames;
            return frames * channels;
        }
    }

    public void Flush()
    {
        lock (gate)
        {
            var played = Played();
            SDL_ClearAudioStream(stream);
            written = taken = lastPlayed = played;
            takenAt = Stopwatch.GetTimestamp();
        }
    }

    public long WrittenFrames
    {
        get { lock (gate) return written; }
    }

    public long PlayedFrames
    {
        get { lock (gate) return Played(); }
    }

    private int QueuedFrames() => SDL_GetAudioStreamQueued(stream) / (channels * sizeof(short));

    private long Played()
    {
        if (!running) return lastPlayed;
        var now = Stopwatch.GetTimestamp();
        var queued = QueuedFrames();
        if (written - queued != taken)
        {
            taken = written - queued;
            takenAt = now;
        }
        // One block is being played and one waits behind it. Between blocks the count moves with
        // the time; once nothing is queued, it runs on until the last block has played too.
        var since = (long)((now - takenAt) * (double)rate / Stopwatch.Frequency);
        var limit = queued == 0 ? 2 * deviceFrames : deviceFrames;
        var estimate = taken - 2 * deviceFrames + Math.Min(since, limit);
        // Never step back, which would show as a stutter
        lastPlayed = Math.Clamp(estimate, lastPlayed, Math.Max(lastPlayed, written));
        return lastPlayed;
    }

    public void Dispose()
    {
        SDL_DestroyAudioStream(stream);
        SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
    }
}
