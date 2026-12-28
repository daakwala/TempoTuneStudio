namespace TempoTuneStudio.Desktop;

/// <summary>
/// Changes pitch and tempo exactly as the Android app does. Samples are interleaved. Preview and
/// export both use this, so that they sound the same.
/// </summary>
public sealed class SoundProcessor(int rate, int channels, Edit edit)
{
    // As on Android, untouched sound does not pass through Sonic at all
    private Sonic? sonic = edit == Edit.None ? null : Create(rate, channels, edit);

    /// <summary>How much of the sound put in has not come out yet, in frames.</summary>
    public int PendingFrames => sonic?.PendingInputFrames ?? 0;

    /// <summary>
    /// Uses other values for all sound that has not come out yet. The sound carries on without a
    /// break. Android ends the sound and starts again instead, which can be heard as a click.
    /// </summary>
    public void ChangeTo(Edit changed)
    {
        if (sonic != null) sonic.ChangeTo(changed.Tempo, changed.PitchFactor);
        else if (changed != Edit.None) sonic = Create(rate, channels, changed);
    }

    public short[] Process(short[] samples)
    {
        if (sonic == null) return samples;
        sonic.QueueInput(samples);
        return sonic.TakeOutput();
    }

    /// <summary>Returns the sound still held back. The processor cannot be used afterwards.</summary>
    public short[] Finish()
    {
        if (sonic == null) return [];
        sonic.QueueEndOfStream();
        return sonic.TakeOutput();
    }

    private static Sonic Create(int rate, int channels, Edit edit) =>
        new(rate, channels, edit.Tempo, edit.PitchFactor, rate);
}
