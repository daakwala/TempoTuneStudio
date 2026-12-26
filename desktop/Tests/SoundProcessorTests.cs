using System.Security.Cryptography;

namespace TempoTuneStudio.Desktop.Tests;

public class SoundProcessorTests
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
