using System.Security.Cryptography;
using Xunit.Abstractions;

namespace TempoTuneStudio.Desktop.Tests;

public class SoundProcessorTests(ITestOutputHelper log)
{
    /// <summary>
    /// The expected values were made by running Sonic.java from Media3 1.3.1, the Android app's
    /// version, on the same signal. They cover the whole range of the controls.
    /// </summary>
    [Theory]
    [InlineData(44100, 1, 5.0f, 1.0f, 132306, "7651e4ef6fd3cc2c")]
    [InlineData(44100, 1, -2.0f, 0.85f, 155827, "2ccea19c6792d229")]
    [InlineData(44100, 1, 3.0f, 1.25f, 105419, "afeb38670a543fc7")]
    [InlineData(44100, 1, 0.0f, 0.5f, 264600, "4e563f5d06af5072")]
    [InlineData(44100, 1, 12.0f, 2.0f, 66145, "343fe4f0edb042dd")]
    [InlineData(44100, 1, -12.0f, 0.75f, 176004, "e6693238321310f7")]
    [InlineData(44100, 1, 0.5f, 1.0f, 132765, "df80c80373659d5e")]
    [InlineData(44100, 1, 0.0f, 1.01f, 130662, "72e03221a113153d")]
    [InlineData(44100, 1, -5.0f, 1.6f, 82621, "4a519bae3ffdf421")]
    [InlineData(44100, 2, 5.0f, 1.0f, 264614, "41ae5bb80d704f17")]
    [InlineData(44100, 2, -2.0f, 0.85f, 311876, "096cb3950a7b0b3d")]
    [InlineData(44100, 2, 3.0f, 1.25f, 211322, "72370a8a72b8ad17")]
    [InlineData(44100, 2, 0.0f, 0.5f, 529200, "8e291497ed9cb0a8")]
    [InlineData(44100, 2, 12.0f, 2.0f, 132290, "887927c790d3570d")]
    [InlineData(44100, 2, -12.0f, 0.75f, 352002, "d0ed4f4d5a7178ce")]
    [InlineData(44100, 2, 0.5f, 1.0f, 264626, "605c5fbd9d90a208")]
    [InlineData(44100, 2, 0.0f, 1.01f, 261474, "b9d31c090607b93c")]
    [InlineData(44100, 2, -5.0f, 1.6f, 165190, "b813289f7b2158bc")]
    [InlineData(48000, 1, 5.0f, 1.0f, 143998, "f2a0e991afd6c40b")]
    [InlineData(48000, 1, -2.0f, 0.85f, 170027, "033e29133d430bde")]
    [InlineData(48000, 1, 3.0f, 1.25f, 114694, "bf4713b47992b8fa")]
    [InlineData(48000, 1, 0.0f, 0.5f, 288000, "fbbda1f7e3cfcf31")]
    [InlineData(48000, 1, 12.0f, 2.0f, 72001, "fcb5912e7d87d907")]
    [InlineData(48000, 1, -12.0f, 0.75f, 191563, "a33cd99f4cc49c42")]
    [InlineData(48000, 1, 0.5f, 1.0f, 144158, "ac0d67703994e4ef")]
    [InlineData(48000, 1, 0.0f, 1.01f, 142506, "a48c4036eb17fed1")]
    [InlineData(48000, 1, -5.0f, 1.6f, 89946, "c75d71c437bea033")]
    [InlineData(48000, 2, 5.0f, 1.0f, 288000, "1e78f420b78fa199")]
    [InlineData(48000, 2, -2.0f, 0.85f, 339280, "8fae784a18a60eab")]
    [InlineData(48000, 2, 3.0f, 1.25f, 229860, "ebdaed9da728d420")]
    [InlineData(48000, 2, 0.0f, 0.5f, 576000, "d5f18e83dbad7106")]
    [InlineData(48000, 2, 12.0f, 2.0f, 144002, "9684659bc0f9d8cb")]
    [InlineData(48000, 2, -12.0f, 0.75f, 383118, "68b014c7ba6253d7")]
    [InlineData(48000, 2, 0.5f, 1.0f, 288488, "8f34981f94cfa473")]
    [InlineData(48000, 2, 0.0f, 1.01f, 284928, "a62da2036654c52f")]
    [InlineData(48000, 2, -5.0f, 1.6f, 179838, "c9e19d2cc374dca6")]
    public void SoundIsIdenticalToTheAndroidApp(
        int rate, int channels, float pitch, float tempo, int length, string hash)
    {
        var result = Process(Signal(rate * 3, channels), rate, channels, new Edit(pitch, tempo), 1024);
        var bytes = new byte[result.Length * 2];
        for (var i = 0; i < result.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), result[i]);
        Assert.Equal(length, result.Length);
        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]);
    }

    [Fact]
    public void SoundIsTheSameHoweverItIsCutUp()
    {
        var signal = Signal(48_000, 2);
        var edit = new Edit(-2f, 0.85f);
        Assert.Equal(Process(signal, 48_000, 2, edit, 48_000), Process(signal, 48_000, 2, edit, 1024));
    }

    [Fact]
    public void UneditedSoundIsUntouched()
    {
        var signal = Signal(48_000, 2);
        Assert.Equal(signal, Process(signal, 48_000, 2, Edit.None, 1024));
    }

    /// <summary>
    /// Drags the controls through a steady tone. A click shows as a bend in the wave that neither
    /// the tone nor its change of pitch can explain.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ChangingTheValuesWhileSoundPlaysMakesNoClick(int channels)
    {
        const int rate = 44_100;
        const double loudness = 16_000;
        const double step = 2 * Math.PI * 220 / rate;
        Edit[] drag =
        [
            Edit.None, new(0.5f), new(1f), new(1.5f), new(3f), new(12f), new(7f), new(0f), new(-0.5f), new(-7f),
            new(-12f), new(-3f), new(0f, 1.01f), new(0f, 1.4f), new(0f, 2f), new(0f, 0.9f), new(0f, 0.5f),
            new(5f, 0.75f), new(-2f, 1.3f), Edit.None, new(3f), new(0f)
        ];
        var processor = new SoundProcessor(rate, channels, drag[0]);
        // As if the tone had been there already
        var (before, last) = ((int)(loudness * Math.Sin(-2 * step)), (int)(loudness * Math.Sin(-step)));
        double sharpest = 0;
        for (var chunk = 0; chunk < drag.Length * 12; chunk++)
        {
            var edit = drag[chunk / 4 % drag.Length];
            var previous = drag[Math.Max(0, chunk / 4 - 1) % drag.Length];
            processor.ChangeTo(edit);
            var tone = Enumerable.Range(chunk * 1024, 1024)
                .SelectMany(i => Enumerable.Repeat((short)(loudness * Math.Sin(i * step)), channels));
            var output = processor.Process([.. tone]);

            var highest = Math.Max(edit.PitchFactor, previous.PitchFactor);
            var natural = loudness * Math.Pow(step * highest, 2) +
                loudness * step * Math.Abs(edit.PitchFactor - previous.PitchFactor);
            for (var i = 0; i < output.Length; i += channels)
            {
                sharpest = Math.Max(sharpest, Math.Abs(before - 2 * last + output[i]) - natural);
                (before, last) = (last, output[i]);
            }
        }
        log.WriteLine($"At most {sharpest:0} sharper than expected");
        Assert.InRange(sharpest, 0, 30);
    }

    [Fact]
    public void PendingSoundIsAccountedForWhenValuesChange()
    {
        // Where the sound has got to must match what has come out, or the pictures would drift
        const int rate = 48_000;
        var processor = new SoundProcessor(rate, 1, Edit.None);
        double expected = 0, from = 0;
        var output = 0;
        Edit[] edits = [new(4f, 1.5f), new(-3f, 0.7f), Edit.None, new(0f, 2f), new(0f, 0.5f)];
        for (var second = 0; second < 50; second++)
        {
            var edit = edits[second % edits.Length];
            processor.ChangeTo(edit);
            var signal = Signal(rate, 1);
            foreach (var chunk in signal.Chunk(1024)) output += processor.Process(chunk).Length;
            var reached = (second + 1.0) * rate - processor.PendingFrames;
            expected += (reached - from) / edit.Tempo;
            from = reached;
            Assert.InRange(output - expected, -rate * 0.03, rate * 0.03);
        }
    }

    private static short[] Process(short[] signal, int rate, int channels, Edit edit, int chunkFrames)
    {
        var processor = new SoundProcessor(rate, channels, edit);
        return [.. signal.Chunk(chunkFrames * channels).SelectMany(processor.Process), .. processor.Finish()];
    }

    // Whole-number arithmetic only, so that every language makes the same signal
    private static short[] Signal(int frames, int channels)
    {
        var signal = new short[frames * channels];
        var noise = 12345;
        for (var i = 0; i < signal.Length; i++)
        {
            var frame = i / channels;
            var period = 100 + frame / 9000 * 37 + i % channels * 11;
            var saw = frame % period * 16000 / period - 8000;
            noise = unchecked(noise * 1103515245 + 12345);
            signal[i] = (short)(saw + (noise >> 16) % 3000);
        }
        return signal;
    }
}
