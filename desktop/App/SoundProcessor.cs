namespace TempoTuneStudio.Desktop;

/// <summary>
/// Changes pitch and tempo exactly as the Android app does. Samples are interleaved. Export must
/// use this too, so that it sounds the same as the preview.
/// </summary>
public sealed class SoundProcessor(int rate, int channels, Edit edit)
{
    // As on Android, untouched sound does not pass through Sonic at all
    private readonly Sonic? sonic =
        edit == Edit.None ? null : new Sonic(rate, channels, edit.Tempo, edit.PitchFactor, rate);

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
}
