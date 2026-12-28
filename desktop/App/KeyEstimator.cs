using System.Numerics;

namespace TempoTuneStudio.Desktop;

/// <param name="Tonic">The note that the key is named after, in semitones above C.</param>
public readonly record struct MusicalKey(int Tonic, bool IsMinor)
{
    private static readonly string[] MajorNames =
        ["C", "D♭", "D", "E♭", "E", "F", "F♯", "G", "A♭", "A", "B♭", "B"];

    private static readonly string[] MinorNames =
        ["C", "C♯", "D", "E♭", "E", "F", "F♯", "G", "G♯", "A", "B♭", "B"];

    public MusicalKey Up(int semitones) => this with { Tonic = ((Tonic + semitones) % 12 + 12) % 12 };

    /// <summary>The usual spelling, such as "B♭ minor".</summary>
    public override string ToString() =>
        IsMinor ? $"{MinorNames[Tonic]} minor" : $"{MajorNames[Tonic]} major";
}

/// <param name="Alternative">The second choice, if it is nearly as likely.</param>
public sealed record KeyEstimate(MusicalKey Key, MusicalKey? Alternative)
{
    /// <summary>The keys as they sound after a change of pitch, such as "A minor, or C major".</summary>
    public string Describe(float pitch) =>
        Alternative is { } other ? $"{Name(Key, pitch)}, or {Name(other, pitch)}" : Name(Key, pitch);

    private static string Name(MusicalKey key, float pitch)
    {
        var below = (int)Math.Floor(pitch);
        return below == pitch ? key.Up(below).ToString() : $"between {key.Up(below)} and {key.Up(below + 1)}";
    }
}

/// <summary>
/// Estimates the key of a song. It measures how much each of the twelve notes is heard, and looks
/// for the major or minor key whose usual mix of notes is the most alike.
/// </summary>
public sealed class KeyEstimator
{
    private const int Size = 8192; // about 0.7 seconds, enough to tell low notes apart
    private const int Hop = Size / 2;
    private const int Reduction = 4; // to about 11 kHz, because higher notes say little about the key
    private const int FilterLength = 64;
    private const double LowestHz = 55;
    private const double HighestHz = 2000;
    private const double BassHz = 220;
    private const double SilentPower = 1e-6;
    private const int PeaksPerFrame = 40;

    // The bass tends to play the note that a chord or a key is named after
    private const double BassShare = 1 / 3.0;

    // Found by trying songs in known keys, and speech, drums and birdsong, which have none
    private const double LeastLikeness = 0.45;
    private const double LeastSpread = 0.25;
    private const double CloseCall = 0.07;

    // How much each note is heard in pieces of a known key, starting from the tonic. From
    // Albrecht and Shanahan, "The Use of Large Corpora to Train a New Type of Key-Finding
    // Algorithm" (2013).
    private static readonly double[] Major =
        [0.238, 0.006, 0.111, 0.006, 0.137, 0.094, 0.016, 0.214, 0.009, 0.080, 0.008, 0.081];

    private static readonly double[] Minor =
        [0.220, 0.006, 0.104, 0.123, 0.019, 0.103, 0.012, 0.214, 0.062, 0.022, 0.061, 0.052];

    private readonly record struct Peak(double Note, double Weight, bool IsBass);

    private readonly int channels;
    private readonly double rate;
    private readonly double[] filter = new double[FilterLength];
    private readonly double[] window = new double[Size];
    private readonly double[] recent = new double[FilterLength];
    private readonly List<double> reduced = [];
    private readonly List<Peak> peaks = [];
    private readonly Complex[] spectrum = new Complex[Size];
    private readonly double[] power = new double[Size / 2];
    private long received;

    public KeyEstimator(int rate, int channels)
    {
        this.channels = channels;
        this.rate = (double)rate / Reduction;
        for (var i = 0; i < FilterLength; i++)
        {
            var x = i - (FilterLength - 1) / 2.0;
            var cut = 0.8 / Reduction;
            filter[i] = Math.Sin(Math.PI * x * cut) / (Math.PI * x) * Hann(i, FilterLength);
        }
        for (var i = 0; i < Size; i++) window[i] = Hann(i, Size);
    }

    /// <summary>Listens to a whole file. Null if no key stands out, as in speech or drums.</summary>
    public static KeyEstimate? Estimate(string path, MediaInfo info, CancellationToken cancel = default)
    {
        using var reader = new SoundReader(path, info);
        var estimator = new KeyEstimator(info.SoundRate, info.SoundChannels);
        while (reader.Read() is { } samples)
        {
            cancel.ThrowIfCancellationRequested();
            estimator.Listen(samples);
        }
        return estimator.Result();
    }

    public void Listen(ReadOnlySpan<short> samples)
    {
        for (var i = 0; i + channels <= samples.Length; i += channels)
        {
            var sum = 0;
            for (var c = 0; c < channels; c++) sum += samples[i + c];
            recent[received++ % FilterLength] = sum / (32768.0 * channels);
            if (received % Reduction != 0) continue;
            var value = 0.0;
            for (var f = 0; f < FilterLength; f++) value += filter[f] * recent[(received + f) % FilterLength];
            reduced.Add(value);
            if (reduced.Count < Size) continue;
            FindPeaks();
            reduced.RemoveRange(0, Hop);
        }
    }

    public KeyEstimate? Result()
    {
        var scores = Scores();
        if (scores.Count == 0 || scores[0].Score < LeastLikeness) return null;
        var close = scores[0].Score - scores[1].Score < CloseCall;
        return new KeyEstimate(scores[0].Key, close ? scores[1].Key : null);
    }

    /// <summary>All keys, the most likely first, or none for noise. A perfect match scores 1.</summary>
    private List<(MusicalKey Key, double Score)> Scores()
    {
        if (peaks.Count == 0) return [];
        var tuning = Tuning();
        var all = new double[12];
        var bass = new double[12];
        foreach (var peak in peaks)
        {
            var note = peak.Note - tuning;
            var nearest = Math.Round(note);
            // Notes that lie between two keys of a piano count less
            var weight = peak.Weight * Math.Pow(Math.Cos(Math.PI * (note - nearest)), 2);
            var name = (int)(nearest % 12);
            all[name] += weight;
            if (peak.IsBass) bass[name] += weight;
        }
        // Noise has all notes in equal measure
        var average = all.Average();
        if (Math.Sqrt(all.Average(a => Math.Pow(a - average, 2))) < LeastSpread * average) return [];

        List<(MusicalKey Key, double Score)> scores = [];
        foreach (var minor in new[] { false, true })
        {
            for (var tonic = 0; tonic < 12; tonic++)
            {
                var profile = minor ? Minor : Major;
                scores.Add((new MusicalKey(tonic, minor),
                    (1 - BassShare) * Likeness(all, profile, tonic) + BassShare * Likeness(bass, profile, tonic)));
            }
        }
        return [.. scores.OrderByDescending(s => s.Score)];
    }

    /// <summary>How far the song as a whole is from standard tuning, in semitones up to a half.</summary>
    private double Tuning()
    {
        var sum = Complex.Zero;
        foreach (var peak in peaks) sum += Complex.FromPolarCoordinates(peak.Weight, 2 * Math.PI * peak.Note);
        return sum.Phase / (2 * Math.PI);
    }

    /// <summary>The correlation between what is heard and what is usual, from -1 to 1.</summary>
    private static double Likeness(double[] heard, double[] profile, int tonic)
    {
        var (meanHeard, meanProfile) = (heard.Average(), profile.Average());
        double both = 0, heardAlone = 0, profileAlone = 0;
        for (var i = 0; i < 12; i++)
        {
            var h = heard[(tonic + i) % 12] - meanHeard;
            var p = profile[i] - meanProfile;
            both += h * p;
            heardAlone += h * h;
            profileAlone += p * p;
        }
        return heardAlone == 0 ? 0 : both / Math.Sqrt(heardAlone * profileAlone);
    }

    private void FindPeaks()
    {
        var loudness = 0.0;
        for (var i = 0; i < Size; i++)
        {
            loudness += reduced[i] * reduced[i];
            spectrum[i] = reduced[i] * window[i];
        }
        if (loudness / Size < SilentPower) return;
        Transform(spectrum);
        for (var i = 0; i < power.Length; i++) power[i] = spectrum[i].Magnitude;

        List<Peak> found = [];
        var last = (int)(HighestHz * Size / rate);
        for (var i = (int)(LowestHz * Size / rate); i <= last; i++)
        {
            if (power[i] <= power[i - 1] || power[i] < power[i + 1]) continue;
            // The top of the peak lies between the measured points
            var (a, b, c) = (Math.Log(power[i - 1] + 1e-12), Math.Log(power[i] + 1e-12), Math.Log(power[i + 1] + 1e-12));
            var top = i + 0.5 * (a - c) / (a - 2 * b + c);
            var hz = top * rate / Size;
            found.Add(new Peak(69 + 12 * Math.Log2(hz / 440), power[i], hz < BassHz));
        }
        found.Sort((x, y) => y.Weight.CompareTo(x.Weight));
        if (found.Count > PeaksPerFrame) found.RemoveRange(PeaksPerFrame, found.Count - PeaksPerFrame);
        // Every moment counts the same, and loud notes do not drown out the soft ones
        var total = found.Sum(p => Math.Sqrt(p.Weight));
        peaks.AddRange(found.Select(p => p with { Weight = Math.Sqrt(p.Weight) / total }));
    }

    private static double Hann(int i, int length) => 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / length);

    /// <summary>A Fourier transform in place, for lengths that are a power of two.</summary>
    private static void Transform(Complex[] data)
    {
        for (int i = 1, j = 0; i < data.Length; i++)
        {
            var bit = data.Length >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (data[i], data[j]) = (data[j], data[i]);
        }
        for (var length = 2; length <= data.Length; length <<= 1)
        {
            var turn = Complex.FromPolarCoordinates(1, -2 * Math.PI / length);
            for (var start = 0; start < data.Length; start += length)
            {
                var factor = Complex.One;
                for (var i = start; i < start + length / 2; i++)
                {
                    var (even, odd) = (data[i], data[i + length / 2] * factor);
                    data[i] = even + odd;
                    data[i + length / 2] = even - odd;
                    factor *= turn;
                }
            }
        }
    }
}
