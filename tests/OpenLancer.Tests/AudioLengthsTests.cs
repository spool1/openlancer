using System;
using System.Diagnostics;
using System.Threading;
using LibreLancer;
using OpenLancer.Editor;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>The lengths of the audio of the comm lines of the mission studio (see <see cref="AudioLengths"/>): a thread
/// of its own measures each audio once, and the key is the content of the bytes.</summary>
public sealed class AudioLengthsTests
{
    // The decoder of the engine uses a native library in the folder of the platform.
    static AudioLengthsTests() => AppHandler.ConsoleInit(silent: true);

    private static double WaitFor(AudioLengths lengths, byte[] wav)
    {
        var clock = Stopwatch.StartNew();
        double seconds;
        while (double.IsNaN(seconds = lengths.Of(wav)) && clock.Elapsed < TimeSpan.FromSeconds(30))
            Thread.Sleep(5);
        return seconds;
    }

    [Fact]
    public void ALengthIsUnknownFirstThenKnownAlsoForACopyOfTheSameBytes()
    {
        var lengths = new AudioLengths();
        var wav = AudioImportTests.Wav(22050, 1, 0.75, AudioImportTests.Sine(0.5));

        Assert.True(double.IsNaN(lengths.Of(wav)));
        Assert.Equal(0.75, WaitFor(lengths, wav), 3);
        // A later read of the same bank gives a new array with the same bytes. It keeps the length at once.
        Assert.Equal(0.75, lengths.Of((byte[])wav.Clone()), 3);
        Assert.Equal(0.75, AudioLengths.LengthOf(wav), 3);
    }

    [Fact]
    public void BytesThatTheDecoderCannotReadGiveANegativeLength()
    {
        var lengths = new AudioLengths();

        Assert.True(WaitFor(lengths, [1, 2, 3, 4]) < 0);

        lengths.Reset();
        Assert.True(double.IsNaN(lengths.Of([1, 2, 3, 4])));
    }
}
