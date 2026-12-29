namespace TempoTuneStudio.Desktop.Tests;

public class KeyEstimatorTests(TestMedia media) : IClassFixture<TestMedia>
{
    private const int Rate = 44_100;

    /// <summary>Four chords in a row, with a bass, as in a simple song.</summary>
    private static short[] Song(int tonic, bool minor, double detune = 0)
    {
        int[][] chords = minor
            ? [[0, 3, 7], [5, 8, 12], [7, 11, 14], [0, 3, 7]]
            : [[0, 4, 7], [5, 9, 12], [7, 11, 14], [0, 4, 7]];
        var song = new double[Rate * 8];
        for (var c = 0; c < 8; c++)
        {
            var chord = chords[c % 4];
            foreach (var note in chord.Select(n => 60 + n).Append(36 + chord[0] % 12))
            {
                var turn = 2 * Math.PI * 440 * Math.Pow(2, (note + tonic + detune - 69) / 12.0) / Rate;
                for (var i = 0; i < Rate; i++)
                {
                    for (var h = 1; h <= 5; h++) song[c * Rate + i] += Math.Sin(turn * h * i) / h * 0.1;
                }
            }
        }
        return [.. song.Select(s => (short)(s * 20_000))];
    }

    private static KeyEstimate? Estimate(short[] sound)
    {
        var estimator = new KeyEstimator(Rate, 1);
        foreach (var chunk in sound.Chunk(1024)) estimator.Listen(chunk);
        return estimator.Result();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKeyIsRecognised(bool minor)
    {
        for (var tonic = 0; tonic < 12; tonic++)
        {
            Assert.Equal(new MusicalKey(tonic, minor), Estimate(Song(tonic, minor))?.Key);
        }
    }

    [Theory]
    [InlineData(-0.35)]
    [InlineData(0.35)]
    public void InstrumentsMayBeOutOfTuneWithAPiano(double detune) =>
        Assert.Equal(new MusicalKey(9, true), Estimate(Song(9, true, detune))?.Key);

    [Fact]
    public void ChangingThePitchMovesTheKey()
    {
        var processor = new SoundProcessor(Rate, 1, new Edit(3f));
        Assert.Equal(new MusicalKey(0, true), Estimate(processor.Process(Song(9, true)))?.Key);
    }

    [Fact]
    public void SilenceAndNoiseHaveNoKey()
    {
        Assert.Null(Estimate(new short[Rate * 4]));
        Assert.Null(Estimate([]));
        var random = new Random(1);
        Assert.Null(Estimate([.. Enumerable.Range(0, Rate * 8).Select(_ => (short)random.Next(-9000, 9000))]));
    }

    private static KeyEstimate? Estimate(string file)
    {
        var info = MediaInfo.Read(file);
        using var reader = new SoundReader(file, info);
        var estimator = new KeyEstimator(info.SoundRate, info.SoundChannels);
        while (reader.Read() is { } samples) estimator.Listen(samples);
        return estimator.Result();
    }

    [Fact]
    public void AFileCanBeEstimated()
    {
        var file = media.Make("a major.m4a", "-f", "lavfi", "-i",
            "aevalsrc='0.2*sin(2*PI*110*t)+0.2*sin(2*PI*440*t)+0.2*sin(2*PI*554.37*t)+0.2*sin(2*PI*659.26*t)':d=5",
            "-c:a", "aac");
        Assert.Equal("A major", Estimate(file)?.Key.ToString());
    }

    [Theory]
    [InlineData(0f, "A minor", "C major")]
    [InlineData(1f, "B♭ minor", "D♭ major")]
    [InlineData(-10f, "B minor", "D major")]
    [InlineData(0.5f, "between A minor and B♭ minor", "between C major and D♭ major")]
    [InlineData(-0.5f, "between G♯ minor and A minor", "between B major and C major")]
    public void KeysAreNamedAsMusiciansWriteThem(float pitch, string expected, string alternative)
    {
        var estimate = new KeyEstimate(new(9, true), new MusicalKey(0, false));
        Assert.Equal(expected, estimate.Describe(pitch));
        Assert.Equal(alternative, estimate.DescribeAlternative(pitch));
    }
}
