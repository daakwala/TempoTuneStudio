using System.Diagnostics;

namespace TempoTuneStudio.Desktop.Tests;

/// <summary>Speakers that play in real time without a sound, and remember what they played.</summary>
internal sealed class SilentOutput(int rate, int channels) : ISoundOutput
{
    private readonly int room = rate * 120 / 1000;
    private readonly List<short> heard = []; // the first channel only
    private readonly Lock gate = new();
    private double played;
    private long? since;

    public long WrittenFrames
    {
        get { lock (gate) return heard.Count; }
    }

    public long PlayedFrames
    {
        get
        {
            lock (gate)
            {
                Advance();
                return (long)played;
            }
        }
    }

    /// <summary>The loudest sample in the last 3 ms played.</summary>
    public int Loudness
    {
        get
        {
            lock (gate)
            {
                var now = (int)PlayedFrames;
                var from = Math.Max(0, now - rate * 3 / 1000);
                var loudest = 0;
                for (var i = from; i < now; i++) loudest = Math.Max(loudest, Math.Abs((int)heard[i]));
                return loudest;
            }
        }
    }

    public void Start()
    {
        lock (gate) since = Stopwatch.GetTimestamp();
    }

    public void Stop()
    {
        lock (gate)
        {
            Advance();
            since = null;
        }
    }

    public int Write(ReadOnlySpan<short> samples)
    {
        lock (gate)
        {
            Advance();
            var frames = Math.Min(samples.Length / channels, room - (heard.Count - (int)played));
            for (var i = 0; i < frames; i++) heard.Add(samples[i * channels]);
            return Math.Max(0, frames) * channels;
        }
    }

    public void Flush()
    {
        lock (gate)
        {
            heard.RemoveRange((int)played, heard.Count - (int)played);
            played = heard.Count;
        }
    }

    public void Dispose()
    {
    }

    private void Advance()
    {
        if (since is not { } from) return;
        var now = Stopwatch.GetTimestamp();
        played = Math.Min(heard.Count, played + (now - from) * (double)rate / Stopwatch.Frequency);
        since = now;
    }
}
