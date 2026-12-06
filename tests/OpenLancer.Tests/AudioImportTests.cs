using System;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer;
using LibreLancer.Media;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio.Agent;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The audio import of new lines (sections B.4, E.1 and H.1 of the dialogue design). Most fixtures are WAV files that
/// the tests make in code. The MP3, Ogg Vorbis and FLAC fixtures are the tone files of <see cref="AudioSamples"/>. The
/// engine decoder reads them, the import makes 16-bit PCM WAV files, mono, at 22,050 Hz, and the tests read the result
/// with the engine decoder again. The tests cover the four formats, the trim, the level, the peak limit, the refusals,
/// the facts of a file without an import and a run while the host without a window is open.
/// </summary>
public sealed class AudioImportTests
{
    static AudioImportTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>A sine of 440 Hz with the peak <paramref name="amplitude"/>.</summary>
    internal static Func<double, double> Sine(double amplitude) => t => amplitude * Math.Sin(2 * Math.PI * 440 * t);

    /// <summary>
    /// A WAV file: each channel has the value of <paramref name="signal"/> at each time in seconds, from -1 to 1. The
    /// samples are integers of <paramref name="bits"/> bits, or floats of 32 or 64 bits when <paramref name="isFloat"/>
    /// is true. With <paramref name="extensible"/>, the format chunk has the extensible form, as audio programs write
    /// it. <paramref name="tag"/> replaces the format tag of the short form.
    /// </summary>
    internal static byte[] Wav(int rate, int channels, double seconds, Func<double, double> signal, int bits = 16,
        bool isFloat = false, bool extensible = false, ushort? tag = null)
    {
        var frames = (int)Math.Round(seconds * rate);
        var size = bits / 8;
        var dataSize = frames * channels * size;
        var formatSize = extensible ? 40 : 16;
        var format = (ushort)(isFloat ? 3 : 1);
        using var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(20 + formatSize + dataSize);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(formatSize);
        writer.Write(extensible ? (ushort)0xFFFE : tag ?? format);
        writer.Write((ushort)channels);
        writer.Write(rate);
        writer.Write(rate * channels * size);
        writer.Write((ushort)(channels * size));
        writer.Write((ushort)bits);
        if (extensible)
        {
            writer.Write((ushort)22);
            writer.Write((ushort)bits);
            writer.Write(channels == 1 ? 4 : 3);
            writer.Write(format);
            writer.Write(new byte[] { 0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71 });
        }
        writer.Write("data"u8);
        writer.Write(dataSize);
        for (var i = 0; i < frames; i++)
        {
            var value = Math.Clamp(signal(i / (double)rate), -1, 1);
            for (var c = 0; c < channels; c++)
            {
                if (isFloat && bits == 64)
                    writer.Write(value);
                else if (isFloat)
                    writer.Write((float)value);
                else if (bits == 8)
                    writer.Write((byte)Math.Clamp(Math.Round(value * 128 + 128), 0, 255));
                else if (bits == 16)
                    writer.Write((short)Math.Clamp(Math.Round(value * 32768), short.MinValue, short.MaxValue));
                else if (bits == 32)
                    writer.Write((int)Math.Clamp(Math.Round(value * 2147483648.0), int.MinValue, int.MaxValue));
                else
                {
                    var s = (int)Math.Clamp(Math.Round(value * 8388608), -8388608, 8388607);
                    writer.Write((byte)s);
                    writer.Write((byte)(s >> 8));
                    writer.Write((byte)(s >> 16));
                }
            }
        }
        writer.Flush();
        return stream.ToArray();
    }

    internal static ImportedAudio Ok(AudioSource source, bool trim = true, bool normalize = true,
        double maxSeconds = AudioImport.DefaultMaxSeconds)
    {
        var audio = AudioImport.Import(source, out var refusal, trim, normalize, maxSeconds);
        Assert.Null(refusal);
        return audio!;
    }

    private static ImportedAudio Ok(byte[] bytes, bool trim = true, bool normalize = true,
        double maxSeconds = AudioImport.DefaultMaxSeconds) =>
        Ok(AudioSource.Of("line.wav", bytes), trim, normalize, maxSeconds);

    private static EditError Refused(byte[] bytes, bool trim = true, double maxSeconds = AudioImport.DefaultMaxSeconds,
        string name = "line.wav")
    {
        var audio = AudioImport.Import(AudioSource.Of(name, bytes), out var refusal, trim, true, maxSeconds);
        Assert.Null(audio);
        return refusal!;
    }

    /// <summary>The 16-bit samples of a result. The engine decoder reads the file, and it must be 16-bit PCM, mono, at
    /// 22,050 Hz.</summary>
    private static short[] Samples(ImportedAudio audio)
    {
        using var decoder = new AudioDecoder(new MemoryStream(audio.Wav));
        Assert.Equal((LdFormat.Mono16, AudioImport.SampleRate), (decoder.Format, decoder.Frequency));
        Assert.True(decoder.GetString(AudioProperty.Codec, out var codec));
        Assert.Equal("pcm", codec);
        using var pcm = new MemoryStream();
        decoder.CopyTo(pcm);
        var bytes = pcm.ToArray();
        return Enumerable.Range(0, bytes.Length / 2).Select(i => BitConverter.ToInt16(bytes, i * 2)).ToArray();
    }

    [Fact]
    public void AStereoSineAt44100HzBecomesMono16BitPcmAt22050Hz()
    {
        var bytes = Wav(44100, 2, 1, Sine(0.25));

        var audio = Ok(bytes, normalize: false);

        var samples = Samples(audio);
        Assert.Equal(22050, samples.Length);
        Assert.InRange(audio.Seconds, 0.999, 1.001);
        Assert.Equal((44100, 2, 0, false), (audio.InputRate, audio.InputChannels, audio.TrimmedMs, audio.Clipped));
        Assert.Equal(("line.wav", AudioSource.Of("x", bytes).Sha256, (long)bytes.Length),
            (audio.SourceName, audio.SourceSha256, audio.SourceSize));
        // The header: RIFF, PCM (format 1), 1 channel, 22,050 Hz, 16 bits.
        Assert.Equal("RIFF", Encoding.ASCII.GetString(audio.Wav, 0, 4));
        Assert.Equal((1, 1, 22050, 16), (BitConverter.ToInt16(audio.Wav, 20), BitConverter.ToInt16(audio.Wav, 22),
            BitConverter.ToInt32(audio.Wav, 24), BitConverter.ToInt16(audio.Wav, 34)));
        // The sine keeps its pitch (880 zero crossings in 1 s) and its level (-15.05 dB RMS, -12.04 dB peak).
        var crossings = Enumerable.Range(1, samples.Length - 1)
            .Count(i => samples[i - 1] < 0 != samples[i] < 0);
        Assert.InRange(crossings, 878, 882);
        Assert.InRange(audio.RmsDb, -15.2, -14.9);
        Assert.InRange(audio.PeakDb, -12.2, -11.9);
    }

    [Fact]
    public void TheTrimRemovesTheSilenceAtTheStartAndTheEndAndKeeps50Ms()
    {
        Func<double, double> tone = Sine(0.25);
        var bytes = Wav(22050, 1, 1.6, t => t is >= 0.3 and < 1.3 ? tone(t) : 0);

        var trimmed = Ok(bytes);
        var kept = Ok(bytes, trim: false);

        // 1 s of sound and 50 ms of silence at each end. The trim looks at parts of 10 ms, so the ends can move by
        // up to 10 ms.
        Assert.InRange(trimmed.Seconds, 1.09, 1.12);
        Assert.InRange(trimmed.TrimmedMs, 480, 510);
        Assert.Equal(1600, (int)Math.Round(trimmed.Seconds * 1000) + trimmed.TrimmedMs);
        Assert.InRange(kept.Seconds, 1.599, 1.601);
        Assert.Equal(0, kept.TrimmedMs);
        // The result keeps the settings of the import, so the editor file of the line can show them.
        Assert.Equal((true, true), (trimmed.TrimSilence, trimmed.Normalize));
        Assert.Equal((false, true), (kept.TrimSilence, kept.Normalize));
        // The first samples of the result are the kept silence.
        Assert.All(Samples(trimmed).Take(1000), s => Assert.Equal(0, s));
    }

    [Fact]
    public void TheLevelStepSetsTheRmsLevelOfTheRetailLines()
    {
        // A sine with an RMS level of -30 dB. Its peak is 3.01 dB above its RMS level.
        var bytes = Wav(22050, 1, 1, Sine(Math.Pow(10, -30 / 20.0) * Math.Sqrt(2)));

        var level = Ok(bytes);
        var asItIs = Ok(bytes, normalize: false);

        Assert.InRange(level.RmsDb, AudioImport.TargetRmsDb - 0.05, AudioImport.TargetRmsDb + 0.05);
        Assert.InRange(level.PeakDb, AudioImport.TargetRmsDb + 2.9, AudioImport.TargetRmsDb + 3.1);
        Assert.InRange(asItIs.RmsDb, -30.05, -29.95);
    }

    [Fact]
    public void ThePeakLimitStopsTheLevelStepBelowMinus1Db()
    {
        // A quiet sine with a short loud burst: the RMS target would push the burst far above full scale.
        Func<double, double> quiet = Sine(0.01);
        Func<double, double> loud = Sine(0.5);
        var bytes = Wav(22050, 1, 1, t => t is >= 0.5 and < 0.505 ? loud(t) : quiet(t));

        var audio = Ok(bytes);

        Assert.InRange(audio.PeakDb, -1.01, AudioImport.PeakLimitDb);
        Assert.True(audio.RmsDb < AudioImport.TargetRmsDb - 3, $"RMS {audio.RmsDb} dB");
        Assert.False(audio.Clipped);
    }

    [Fact]
    public void ASilentFileIsRefused()
    {
        var zero = Wav(22050, 1, 1, _ => 0);
        var quiet = Wav(22050, 1, 1, Sine(Math.Pow(10, -60 / 20.0)));

        var trimmed = Refused(zero);
        var below = Refused(quiet);
        var kept = Refused(zero, trim: false);

        Assert.Equal((EditErrorKind.InvalidValue, AudioImport.Silent), (trimmed.Kind, trimmed.Detail));
        Assert.Equal("The audio of line.wav is silent after the trim.", trimmed.Message);
        Assert.Equal(AudioImport.Silent, below.Detail);
        Assert.Equal("The audio of line.wav is silent.", kept.Message);
    }

    [Fact]
    public void AudioLongerThanTheLimitIsRefused()
    {
        Func<double, double> tone = Sine(0.25);
        var long3 = Wav(8000, 1, 3, tone);
        // 1.8 s of sound between 1 s of silence at each end: 1.9 s after the trim.
        var padded = Wav(8000, 1, 3.8, t => t is >= 1 and < 2.8 ? tone(t) : 0);
        // Two short sounds 3 s apart.
        var apart = Wav(8000, 1, 4, t => t < 0.5 || t >= 3.5 ? tone(t) : 0);

        var refused = Refused(long3, maxSeconds: 2);
        var untrimmed = Refused(padded, trim: false, maxSeconds: 2);
        var fits = Ok(padded, maxSeconds: 2);
        var separate = Refused(apart, maxSeconds: 2);

        Assert.Equal((EditErrorKind.Limit, AudioImport.TooLong), (refused.Kind, refused.Detail));
        Assert.Equal(
            "The audio of line.wav is longer than 2 s after the trim. A line can have at most 2 s. Cut the audio into shorter lines.",
            refused.Message);
        Assert.Equal(
            "The audio of line.wav is longer than 2 s. A line can have at most 2 s. Cut the audio into shorter lines.",
            untrimmed.Message);
        Assert.InRange(fits.Seconds, 1.89, 1.92);
        Assert.Equal(AudioImport.TooLong, separate.Detail);
    }

    [Fact]
    public void EightBitInputIsRead()
    {
        var audio = Ok(Wav(11025, 1, 1, Sine(0.5), bits: 8), normalize: false);

        Assert.Equal((11025, 1), (audio.InputRate, audio.InputChannels));
        Assert.Equal(22050, Samples(audio).Length);
        Assert.InRange(audio.PeakDb, -6.3, -5.8);
    }

    /// <summary>
    /// The tone files of <see cref="AudioSamples"/>: the file name, the sample rate, the channels, the length of the
    /// sine in seconds, the silence that the decoder can add in seconds, and the peak level in dB.
    /// <para>The decoder removes the encoder delay and the padding of an MP3 file only when the tag of the first frame
    /// names the LAME encoder. The tag of ffmpeg names ffmpeg, so the decoder keeps the delay (576 samples), the
    /// padding (1,404 samples) and the silent frame of the tag (1,152 samples). Together they are 71 ms.</para>
    /// </summary>
    public static TheoryData<string, int, int, double, double, double> ToneFiles => new()
    {
        { "tone.mp3", 44100, 2, 1, (576 + 1404 + 1152) / 44100.0, -21.07 },
        { "tone-lame.mp3", 44100, 2, 1, 0, -21.07 },
        { "tone.ogg", 48000, 1, 0.75, 0, -18.06 },
        { "tone.flac", 16000, 2, 0.5, 0, -21.07 },
    };

    [Theory]
    [MemberData(nameof(ToneFiles))]
    public void AnMp3OggOrFlacToneFileBecomesMono16BitPcmAt22050Hz(string name, int rate, int channels,
        double seconds, double addedSilence, double peakDb)
    {
        var bytes = name switch
        {
            "tone.mp3" => AudioSamples.Mp3,
            "tone-lame.mp3" => AudioSamples.Mp3WithLameName,
            "tone.ogg" => AudioSamples.Ogg,
            _ => AudioSamples.Flac,
        };
        Assert.Null(AudioImport.ExtensionProblem(name));

        // With the trim off, the result has the length of the decoded file.
        var audio = Ok(AudioSource.Of(name, bytes), trim: false, normalize: false);

        Assert.Equal((rate, channels, 0, false), (audio.InputRate, audio.InputChannels, audio.TrimmedMs, audio.Clipped));
        var samples = Samples(audio);
        Assert.Equal(samples.Length / (double)AudioImport.SampleRate, audio.Seconds, 9);
        Assert.InRange(audio.Seconds, seconds - 0.001, seconds + addedSilence + 0.001);
        // The sine keeps its pitch (880 crossings of zero in 1 s). Samples at or below -50 dB do not count, because the
        // silence of an MP3 file is not exactly zero.
        Assert.InRange(Crossings(samples, 100), 880 * seconds - 3, 880 * seconds + 3);
        // The mix to mono keeps the level of the channels, because they have the same sine.
        Assert.InRange(audio.PeakDb, peakDb - 0.5, peakDb + 0.5);
    }

    /// <summary>The changes of the sign between the samples whose size is more than <paramref name="floor"/>.</summary>
    private static int Crossings(short[] samples, int floor)
    {
        var count = 0;
        var last = 0;
        foreach (var sample in samples)
        {
            if (Math.Abs((int)sample) <= floor)
                continue;
            var sign = Math.Sign(sample);
            if (last != 0 && sign != last)
                count++;
            last = sign;
        }
        return count;
    }

    /// <summary>The WAV forms that audio programs and speech services write: 24-bit and 32-bit samples, float samples
    /// and the extensible form of the format chunk. The engine decoder does not read them, so the import reads them
    /// itself. The bits, true for float samples, and true for the extensible form.</summary>
    public static TheoryData<int, bool, bool> WavForms => new()
    {
        { 24, false, false },
        { 24, false, true },
        { 32, false, false },
        { 32, true, false },
        { 32, true, true },
        { 64, true, false },
        { 16, false, true },
        { 8, false, true },
    };

    [Theory]
    [MemberData(nameof(WavForms))]
    public void EachWavFormWithPcmOrFloatSamplesBecomesMono16BitPcmAt22050Hz(int bits, bool isFloat, bool extensible)
    {
        var bytes = Wav(44100, 2, 1, Sine(0.25), bits, isFloat, extensible);

        var audio = Ok(bytes, normalize: false);
        var facts = AudioImport.Describe(AudioSource.Of("line.wav", bytes), out var refusal);

        Assert.Null(refusal);
        Assert.Equal(new AudioFacts("wav", 2, 44100, 1), facts);
        Assert.Equal((44100, 2, false), (audio.InputRate, audio.InputChannels, audio.Clipped));
        var samples = Samples(audio);
        Assert.Equal(22050, samples.Length);
        Assert.InRange(Enumerable.Range(1, samples.Length - 1).Count(i => samples[i - 1] < 0 != samples[i] < 0),
            878, 882);
        Assert.InRange(audio.PeakDb, bits == 8 ? -12.4 : -12.2, -11.9);
    }

    [Fact]
    public void ADeepOrFloatWavFileAtFullScaleIsMarkedAsClipped()
    {
        Assert.True(Ok(Wav(22050, 1, 1, Sine(1.5), bits: 24)).Clipped);
        Assert.True(Ok(Wav(22050, 1, 1, Sine(1.5), bits: 32, isFloat: true)).Clipped);
        Assert.False(Ok(Wav(22050, 1, 1, Sine(0.9), bits: 24)).Clipped);
        Assert.False(Ok(Wav(22050, 1, 1, Sine(0.9), bits: 64, isFloat: true)).Clipped);
    }

    [Fact]
    public void AWavFileThatOpenLancerDoesNotReadIsRefusedWithTheReasonAndTheAdvice()
    {
        var channels = Refused(Wav(22050, 6, 1, Sine(0.5)));
        var bits = Refused(Wav(22050, 1, 1, Sine(0.5), bits: 24, isFloat: true));
        var compressed = Refused(Wav(22050, 1, 1, Sine(0.5), tag: 2));

        Assert.Equal((EditErrorKind.InvalidValue, AudioImport.Unreadable), (channels.Kind, channels.Detail));
        Assert.Equal("OpenLancer cannot read line.wav: the file has 6 channels. Export it with 1 or 2 channels.",
            channels.Message);
        Assert.Equal(
            "OpenLancer cannot read line.wav: the file has 24-bit float samples. Export it as 16-bit PCM WAV or as FLAC.",
            bits.Message);
        Assert.Equal(
            "OpenLancer cannot read line.wav: the WAV file has compressed audio that OpenLancer does not read. Export it as 16-bit PCM WAV or as FLAC.",
            compressed.Message);
    }

    [Fact]
    public void AFileThatIsNotAudioIsRefusedWithTheReasonOfTheDecoder()
    {
        var refusal = Refused(Encoding.ASCII.GetBytes("This text is not audio. It has no header of a sound file."),
            name: "notes.wav");

        Assert.Equal(
            "OpenLancer cannot read notes.wav: unable to detect file type. Give a WAV, MP3, Ogg or FLAC file.",
            refusal.Message);
    }

    /// <summary>The facts of a file come from the decoder without an import: the container and the codec, the channels,
    /// the sample rate and the length of the decoded audio.</summary>
    [Fact]
    public void TheFactsOfAFileComeFromTheDecoder()
    {
        static AudioFacts Facts(string name, byte[] bytes) => AudioImport.Describe(AudioSource.Of(name, bytes),
            out var refusal) ?? throw new InvalidOperationException(refusal!.Message);

        Assert.Equal(new AudioFacts("wav", 2, 44100, 1.5), Facts("line.wav", Wav(44100, 2, 1.5, Sine(0.25))));
        Assert.Equal(new AudioFacts("wav", 1, 22050, 0.5), Facts("line.wav", Wav(22050, 1, 0.5, Sine(0.25), bits: 8)));
        Assert.Equal(new AudioFacts("flac", 2, 16000, 0.5), Facts("tone.flac", AudioSamples.Flac));
        var ogg = Facts("tone.ogg", AudioSamples.Ogg);
        Assert.Equal(("ogg_vorbis", 1, 48000), (ogg.Format, ogg.Channels, ogg.SampleRate));
        Assert.Equal(0.75, ogg.Seconds, 0.001);
        // The decoder keeps the delay, the padding and the silent frame of the tag of an MP3 file from ffmpeg.
        var mp3 = Facts("tone.mp3", AudioSamples.Mp3);
        Assert.Equal(("mp3", 2, 44100), (mp3.Format, mp3.Channels, mp3.SampleRate));
        Assert.Equal((44100 + 576 + 1404 + 1152) / 44100.0, mp3.Seconds, 0.001);
        Assert.Equal(1, Facts("tone-lame.mp3", AudioSamples.Mp3WithLameName).Seconds, 0.001);
    }

    /// <summary>A file that the decoder cannot read gives no facts and the refusal of the import.</summary>
    [Fact]
    public void AFileThatTheDecoderCannotReadGivesNoFactsAndTheRefusal()
    {
        var notAudio = AudioImport.Describe(AudioSource.Of("notes.wav", Encoding.ASCII.GetBytes("This text is not audio.")),
            out var notAudioRefusal);
        var surround = AudioImport.Describe(AudioSource.Of("line.wav", Wav(22050, 6, 1, Sine(0.5))),
            out var surroundRefusal);

        Assert.Null(notAudio);
        Assert.Equal((EditErrorKind.InvalidValue, AudioImport.Unreadable), (notAudioRefusal!.Kind, notAudioRefusal.Detail));
        Assert.Null(surround);
        Assert.Equal("OpenLancer cannot read line.wav: the file has 6 channels. Export it with 1 or 2 channels.",
            surroundRefusal!.Message);
    }

    /// <summary>The levels of a file are of the mix to mono: a sine with the peak 0.5 has a peak of -6 dB and an RMS level
    /// of -9 dB. The silence at the start counts the parts of 10 ms at or below -50 dB before the sound. A file of
    /// silence is silent from start to end. The decoder reads an Ogg file too.</summary>
    [Fact]
    public void TheLevelsOfAFileGiveThePeakTheRmsLevelTheClipsAndTheSilenceAtTheStart()
    {
        static AudioLevels Levels(string name, byte[] bytes) => AudioImport.Measure(AudioSource.Of(name, bytes),
            out var refusal) ?? throw new InvalidOperationException(refusal!.Message);

        var line = Levels("line.wav", Wav(44100, 2, 1, t => t < 0.25 ? 0 : 0.5 * Math.Sin(2 * Math.PI * 440 * t)));
        Assert.Equal(new AudioFacts("wav", 2, 44100, 1), line.Facts);
        Assert.Equal(-6.02, line.PeakDb, 0.01);
        Assert.Equal(-10.28, line.RmsDb, 0.02);
        Assert.False(line.Clipped);
        Assert.Equal(250, line.LeadingSilenceMs);

        var silent = Levels("silence.wav", Wav(22050, 1, 0.5, _ => 0));
        Assert.Equal((-200.0, -200.0, 500), (silent.PeakDb, silent.RmsDb, silent.LeadingSilenceMs));
        Assert.True(Levels("loud.wav", Wav(22050, 1, 0.5, Sine(1.5))).Clipped);
        var ogg = Levels("tone.ogg", AudioSamples.Ogg);
        Assert.Equal(("ogg_vorbis", 0.75), (ogg.Facts.Format, Math.Round(ogg.Facts.Seconds, 2)));
        // The sine of the Ogg file has a peak of -18 dB. The codec changes the samples a little.
        Assert.InRange(ogg.PeakDb, -19, -17);

        Assert.Null(AudioImport.Measure(AudioSource.Of("notes.wav", Encoding.ASCII.GetBytes("This text is not audio.")),
            out var refusal));
        Assert.Equal(AudioImport.Unreadable, refusal!.Detail);
    }

    [Fact]
    public void ClippedInputIsMarked()
    {
        var clipped = Ok(Wav(22050, 1, 1, Sine(1.5)));
        var clean = Ok(Wav(22050, 1, 1, Sine(0.9)));

        Assert.True(clipped.Clipped);
        Assert.False(clean.Clipped);
        Assert.True(clipped.PeakDb <= AudioImport.PeakLimitDb);
    }

    [Fact]
    public void AFileLargerThan50MbIsRefusedBeforeTheDecode()
    {
        var size = AudioImport.SizeProblem("big.wav", AudioImport.MaxInputBytes + 1);
        var import = AudioImport.Import(new AudioSource("big.wav", new byte[AudioImport.MaxInputBytes + 1], ""),
            out var refusal);

        Assert.Null(AudioImport.SizeProblem("big.wav", AudioImport.MaxInputBytes));
        Assert.Equal((EditErrorKind.Limit, AudioImport.TooLarge), (size!.Kind, size.Detail));
        // The size rounds up, so a file over the limit never shows the limit.
        Assert.Equal("The file big.wav has 50.1 MB. An audio file can have at most 50 MB.", size.Message);
        Assert.StartsWith("The file big.wav has 60.0 MB.",
            AudioImport.SizeProblem("big.wav", 60L * 1024 * 1024)!.Message);
        Assert.Null(import);
        Assert.Equal(size, refusal);
    }

    /// <summary>The host of <c>oltool mcp serve</c> is open while the import reads a file of the import folder. The
    /// engine decoder loads in the same process.</summary>
    [Fact]
    public void TheImportRunsWhileTheHostWithoutAWindowIsOpen()
    {
        using var ws = SceneWorkspace.Create();
        using var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions());
        var folder = new AudioFolder(ws.ProfilePath);
        Directory.CreateDirectory(folder.FullPath);
        File.WriteAllBytes(Path.Combine(folder.FullPath, "vane_01.wav"), Wav(44100, 2, 1.5, Sine(0.25)));

        var audio = Ok(folder.Read("vane_01.wav"));

        Assert.True(host.Session.HoldsLock);
        Assert.Equal("vane_01.wav", audio.SourceName);
        Assert.Equal(33075, Samples(audio).Length);
        Assert.InRange(audio.RmsDb, AudioImport.TargetRmsDb - 0.05, AudioImport.TargetRmsDb + 0.05);
    }
}
