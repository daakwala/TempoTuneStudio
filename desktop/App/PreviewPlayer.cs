namespace TempoTuneStudio.Desktop;

/// <summary>
/// Plays a file with live pitch and tempo. The sound sets the pace, and each picture is shown when
/// the sound reaches it, so the two cannot drift apart.
/// </summary>
/// <remarks>
/// Sound and pictures are decoded on a thread each. The other members can be used from anywhere
/// and return at once, except <see cref="TakeFrame"/>, which belongs to the thread that draws.
/// </remarks>
public sealed class PreviewPlayer : IDisposable
{
    private const int IdleMs = 5;
    private const int QueuePollMs = 4;
    private const int FramesAhead = 4;
    private const long MaxGapUs = 40_000;
    private const long SilenceUs = 20_000;
    private const long MaxLateUs = 80_000;
    private const long EndMarginUs = 50_000;
    private const long SeekMarginUs = 1_000;

    private sealed record SeekRequest(long TargetUs);

    private readonly string path;
    private readonly ISoundOutput output;
    private readonly PlaybackClock clock;
    private readonly List<Thread> threads = [];

    private volatile Edit edit = Edit.None;
    private volatile bool playing;
    private volatile bool closed;
    private volatile string? error;
    private volatile SeekRequest seek = new(0);
    private volatile SeekRequest? soundSeek; // the last one the sound has carried out

    // Pictures decoded ahead of time. The lock is also what the decoder waits on.
    private readonly object frameGate = new();
    private readonly Queue<VideoFrame> frames = new();
    private SeekRequest? frameSeek; // the seek that they follow
    private VideoFrame? landed; // where a seek ended up, to be shown at once
    private VideoFrame? shown;
    private PictureReader? pictures;
    private int skippedFrames;

    public PreviewPlayer(string path, MediaInfo info, Func<int, int, ISoundOutput>? openOutput = null)
    {
        this.path = path;
        Info = info;
        output = (openOutput ?? ((rate, channels) => new SpeakerOutput(rate, channels)))(
            info.SoundRate, info.SoundChannels);
        clock = new PlaybackClock(info.SoundRate);
        StartThread("Preview sound", PlaySound);
        if (info.Picture != null) StartThread("Preview pictures", () => DecodePictures(info.Picture));
    }

    public MediaInfo Info { get; }

    /// <summary>Pitch and tempo. A change is heard once the sound already queued has played.</summary>
    public Edit Edit
    {
        get => edit;
        set => edit = value;
    }

    public bool IsPlaying => playing;

    /// <summary>Set if playing had to stop, with a message for the user.</summary>
    public string? Error => error;

    /// <summary>Pictures left out because the computer could not keep up.</summary>
    public int SkippedFrames => Volatile.Read(ref skippedFrames);

    /// <summary>The position in the file of the sound being heard now.</summary>
    public long PositionUs
    {
        get
        {
            var wanted = seek;
            return soundSeek != wanted
                ? wanted.TargetUs
                : Math.Clamp(clock.MediaUs(output.PlayedFrames), 0, Info.DurationUs);
        }
    }

    public void Play()
    {
        if (PositionUs >= Info.DurationUs - EndMarginUs) SeekTo(0);
        playing = true;
    }

    public void Pause() => playing = false;

    public void SeekTo(long timeUs) => seek = new SeekRequest(Math.Clamp(timeUs, 0, Info.DurationUs));

    /// <summary>
    /// The picture to show from now on, or null if it has not changed. It is only valid until the
    /// next call that returns another.
    /// </summary>
    public VideoFrame? TakeFrame()
    {
        lock (frameGate)
        {
            var next = landed;
            landed = null;
            if (next == null && frameSeek == seek)
            {
                var position = PositionUs;
                while (frames.TryPeek(out var first) && first.TimeUs <= position)
                {
                    if (next != null) pictures?.Recycle(next);
                    next = frames.Dequeue();
                }
            }
            if (next == null) return null;
            if (shown != null) pictures?.Recycle(shown);
            shown = next;
            Monitor.PulseAll(frameGate);
            return next;
        }
    }

    public void Dispose()
    {
        closed = true;
        lock (frameGate) Monitor.PulseAll(frameGate);
        foreach (var thread in threads) thread.Join();
        output.Dispose();
    }

    private void StartThread(string name, Action work)
    {
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                error = e is MediaException ? e.Message : "This file can't be played";
                playing = false;
            }
        })
        { Name = name, IsBackground = true };
        threads.Add(thread);
        thread.Start();
    }

    private void PlaySound()
    {
        using var reader = new SoundReader(path, Info);
        var channels = Info.SoundChannels;
        var current = edit;
        var processor = new SoundProcessor(Info.SoundRate, channels, current);
        var pending = new Queue<short[]>();
        var pendingFrom = 0; // how much of the first one has been written
        var pendingFrames = 0L;
        var mediaUs = 0L; // how far into the file the processor has been fed
        var running = false;
        var sourceEnded = false;

        void Queue(short[] samples)
        {
            if (samples.Length == 0) return;
            pending.Enqueue(samples);
            pendingFrames += samples.Length / channels;
        }

        // Returns false if the output is full for now
        bool WritePending()
        {
            var written = output.Write(pending.Peek().AsSpan(pendingFrom));
            pendingFrom += written;
            pendingFrames -= written / channels;
            if (pendingFrom == pending.Peek().Length)
            {
                pending.Dequeue();
                pendingFrom = 0;
            }
            return written > 0;
        }

        while (!closed)
        {
            var wanted = seek;
            if (soundSeek != wanted)
            {
                if (running) output.Stop();
                running = false;
                output.Flush();
                reader.Seek(wanted.TargetUs);
                pending.Clear();
                pendingFrom = 0;
                pendingFrames = 0;
                mediaUs = wanted.TargetUs;
                sourceEnded = false;
                current = edit;
                processor = new SoundProcessor(Info.SoundRate, channels, current);
                clock.Restart(output.WrittenFrames, mediaUs, current.Tempo);
                soundSeek = wanted;
            }

            if (playing != running)
            {
                running = !running;
                if (running) output.Start();
                else output.Stop();
            }
            if (!running)
            {
                Thread.Sleep(IdleMs);
                continue;
            }

            if (pending.Count > 0)
            {
                if (!WritePending()) Thread.Sleep(QueuePollMs);
                continue;
            }

            var asked = edit;
            if (asked != current)
            {
                // What was fed in so far still comes out with the old values
                Queue(processor.Finish());
                clock.Change(output.WrittenFrames + pendingFrames, mediaUs, asked.Tempo);
                processor = new SoundProcessor(Info.SoundRate, channels, asked);
                current = asked;
                continue;
            }

            if (!sourceEnded)
            {
                if (reader.Read() is not { } chunk)
                {
                    sourceEnded = true;
                    continue;
                }
                // Keeps the pictures in step if the sound starts late or has a hole in it
                var gapUs = chunk.TimeUs - mediaUs;
                if (gapUs > MaxGapUs)
                {
                    Queue(processor.Process(Silence(gapUs)));
                    mediaUs = chunk.TimeUs;
                }
                Queue(processor.Process(chunk.Samples));
                mediaUs += chunk.Samples.Length / channels * 1_000_000L / Info.SoundRate;
            }
            else if (mediaUs < Info.DurationUs)
            {
                // The pictures go on after the sound has ended
                var restUs = Math.Min(Info.DurationUs - mediaUs, SilenceUs);
                Queue(processor.Process(Silence(restUs)));
                mediaUs += restUs;
            }
            else
            {
                Queue(processor.Finish());
                processor = new SoundProcessor(Info.SoundRate, channels, current);
                bool Interrupted() => closed || !playing || seek != wanted;
                while (!Interrupted() && pending.Count > 0)
                {
                    if (!WritePending()) Thread.Sleep(QueuePollMs);
                }
                while (!Interrupted() && output.PlayedFrames < output.WrittenFrames)
                {
                    Thread.Sleep(QueuePollMs);
                }
                if (!Interrupted()) playing = false;
            }
        }
    }

    private short[] Silence(long us) => new short[us * Info.SoundRate / 1_000_000 * Info.SoundChannels];

    private void DecodePictures(PictureInfo picture)
    {
        using var reader = new PictureReader(path, picture);
        lock (frameGate) pictures = reader;
        SeekRequest? current = null;
        var skipUntilUs = 0L;
        var ended = false;

        while (!closed)
        {
            var wanted = seek;
            if (current != wanted)
            {
                current = wanted;
                lock (frameGate)
                {
                    while (frames.TryDequeue(out var old)) reader.Recycle(old);
                    frameSeek = wanted;
                }
                reader.Seek(wanted.TargetUs);
                // Show where the seek landed at once, also while paused
                var first = reader.Read(wanted.TargetUs - SeekMarginUs);
                ended = first == null;
                skipUntilUs = 0;
                if (first == null) continue;
                lock (frameGate)
                {
                    if (landed != null) reader.Recycle(landed);
                    landed = first;
                }
                continue;
            }

            lock (frameGate)
            {
                if (ended || frames.Count >= FramesAhead)
                {
                    Monitor.Wait(frameGate, IdleMs);
                    continue;
                }
            }

            var frame = reader.Read(skipUntilUs);
            skipUntilUs = 0;
            if (frame == null)
            {
                ended = true;
                continue;
            }
            var position = PositionUs;
            if (seek == wanted && position - frame.TimeUs > MaxLateUs)
            {
                // Too slow for this file: leave some pictures out to catch up
                Interlocked.Increment(ref skippedFrames);
                skipUntilUs = position;
                reader.Recycle(frame);
                continue;
            }
            lock (frameGate) frames.Enqueue(frame);
        }
    }
}
