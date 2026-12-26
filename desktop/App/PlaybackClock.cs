namespace TempoTuneStudio.Desktop;

/// <summary>
/// Translates how much sound the speakers have played into a position in the file. The tempo can
/// change at any moment, so each stretch of output remembers where in the file it began.
/// </summary>
public sealed class PlaybackClock(int rate)
{
    private readonly record struct Stretch(long FirstFrame, long MediaUs, float Tempo);

    private readonly Queue<Stretch> later = new();
    private readonly Lock gate = new();
    private Stretch current;

    /// <summary>Forgets everything and starts at a position, for example after a seek.</summary>
    public void Restart(long firstFrame, long mediaUs, float tempo)
    {
        lock (gate)
        {
            later.Clear();
            current = new Stretch(firstFrame, mediaUs, tempo);
        }
    }

    /// <summary>From an output frame on, the sound comes from a position at a new tempo.</summary>
    public void Change(long firstFrame, long mediaUs, float tempo)
    {
        lock (gate) later.Enqueue(new Stretch(firstFrame, mediaUs, tempo));
    }

    /// <summary>The position in the file of an output frame. Frames must not go backwards.</summary>
    public long MediaUs(long playedFrame)
    {
        lock (gate)
        {
            while (later.TryPeek(out var next) && next.FirstFrame <= playedFrame)
            {
                current = later.Dequeue();
            }
            var played = Math.Max(0, playedFrame - current.FirstFrame);
            var position = current.MediaUs + (long)(played * 1_000_000.0 / rate * current.Tempo);
            return later.TryPeek(out var following) ? Math.Min(position, following.MediaUs) : position;
        }
    }
}
