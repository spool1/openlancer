using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using LibreLancer.ContentEdit;
using LibreLancer.Media;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing.Commands;

namespace OpenLancer.Runtime.Audio;

/// <summary>The facts of an audio file that the engine decoder reads (see <see cref="AudioImport.Describe"/>).</summary>
/// <param name="Format">The container and the codec, for example <c>wav</c>, <c>wav_mp3</c>, <c>mp3</c>,
/// <c>ogg_vorbis</c> or <c>flac</c>, or null when the decoder does not give them.</param>
/// <param name="Channels">The channels: 1 or 2.</param>
/// <param name="SampleRate">The sample rate in Hz.</param>
/// <param name="Seconds">The length of the decoded audio in seconds.</param>
public sealed record AudioFacts(string? Format, int Channels, int SampleRate, double Seconds);

/// <summary>The facts and the levels of an audio file that the engine decoder reads (see
/// <see cref="AudioImport.Measure"/>). The levels are of the mix of the channels to mono, the mix that the import
/// makes.</summary>
/// <param name="Facts">The facts of the file.</param>
/// <param name="PeakDb">The highest sample, in dB of full scale.</param>
/// <param name="RmsDb">The RMS level of all samples, in dB of full scale.</param>
/// <param name="Clipped">True when a channel has a run of samples at full scale, a sign of distortion.</param>
/// <param name="LeadingSilenceMs">The milliseconds of silence at the start: the parts of 10 ms before the first part
/// whose RMS level is above <see cref="AudioImport.SilenceDb"/>. All of the audio when no part is above it.</param>
public sealed record AudioLevels(AudioFacts Facts, double PeakDb, double RmsDb, bool Clipped, int LeadingSilenceMs);

/// <summary>
/// Makes the audio of a new line from a file of the user. The import reads WAV files with PCM or float samples itself
/// (see <see cref="WavInput"/>). It reads MP3 data in a WAV file, MP3, Ogg Vorbis and FLAC through the engine decoder. It
/// mixes the channels to mono, changes the sample rate to 22,050 Hz, removes the
/// silence at the start and the end, sets the level and writes a 16-bit PCM WAV file. Both retail games play such a
/// file in a voice bank, so the import needs no encoder. It never uses the MP3 encoder of the engine, because the
/// OpenLancer builds do not have it.
/// <para>The decoder removes the encoder delay and padding of an MP3 file only when the file starts with a frame whose
/// tag names the LAME encoder, or when a WAV file has the <c>fact</c> and <c>trim</c> chunks. Other MP3 files keep this
/// silence, for example a file from ffmpeg or a file with an ID3 tag at the start. At 44,100 Hz it is about 70 ms in
/// all. The trim removes the part that is more than the <see cref="KeepMs"/> that it keeps.</para>
/// <para>The engine decoder must be able to load, so a program calls <c>AppHandler.ConsoleInit</c> first.</para>
/// </summary>
public static partial class AudioImport
{
    /// <summary>The sample rate of an imported line, in Hz.</summary>
    public const int SampleRate = 22050;

    /// <summary>The largest input file in bytes (50 MB).</summary>
    public const long MaxInputBytes = 50L * 1024 * 1024;

    /// <summary>The default largest length of a line in seconds.</summary>
    public const double DefaultMaxSeconds = 60;

    /// <summary>The RMS level that the level step sets: the median level of 200 retail voice lines in each game.</summary>
    public const double TargetRmsDb = -11.1;

    /// <summary>The highest peak that the level step allows.</summary>
    public const double PeakLimitDb = -1;

    /// <summary>The trim removes each part of 10 ms at the start and the end whose RMS level is at or below this
    /// level.</summary>
    public const double SilenceDb = -50;

    /// <summary>The trim keeps this much of the silence before and after the sound.</summary>
    public const int KeepMs = 50;

    /// <summary>The detail code of a file that the decoder cannot read.</summary>
    public const string Unreadable = "AudioUnreadable";

    /// <summary>The detail code of a file with no sound.</summary>
    public const string Silent = "AudioSilent";

    /// <summary>The detail code of audio that is longer than the limit.</summary>
    public const string TooLong = "AudioTooLong";

    /// <summary>The detail code of a file that is larger than <see cref="MaxInputBytes"/>.</summary>
    public const string TooLarge = "AudioTooLarge";

    private const int FrameMs = 10;

    /// <summary>The kinds of file that the import reads, each with its extension in lowercase. The engine decoder also
    /// reads Opus, but only when it finds the libopusfile library, and the OpenLancer builds do not have it.</summary>
    private static readonly (string Kind, string Extension)[] Formats =
        [("WAV", ".wav"), ("MP3", ".mp3"), ("Ogg", ".ogg"), ("FLAC", ".flac")];

    /// <summary>The extensions of the files that the import reads, in lowercase.</summary>
    public static readonly IReadOnlyList<string> Extensions = Array.ConvertAll(Formats, format => format.Extension);

    /// <summary>
    /// The audio of a new line, or null with the refusal: <see cref="TooLarge"/> and <see cref="TooLong"/> have the
    /// kind <see cref="EditErrorKind.Limit"/>, <see cref="Unreadable"/> and <see cref="Silent"/> have the kind
    /// <see cref="EditErrorKind.InvalidValue"/>.
    /// </summary>
    /// <param name="source">The input file.</param>
    /// <param name="refusal">Why the import refuses the file, or null.</param>
    /// <param name="trimSilence">Remove the silence at the start and the end, and keep <see cref="KeepMs"/> of
    /// it.</param>
    /// <param name="normalize">Set the RMS level to <see cref="TargetRmsDb"/>, with the peak at most
    /// <see cref="PeakLimitDb"/>.</param>
    /// <param name="maxSeconds">The largest length of the line after the trim.</param>
    public static ImportedAudio? Import(AudioSource source, out EditError? refusal, bool trimSilence = true,
        bool normalize = true, double maxSeconds = DefaultMaxSeconds)
    {
        var input = Open(source, out refusal);
        if (input == null)
            return null;
        Collected collected;
        int rate, channels;
        using (input)
        {
            rate = input.Rate;
            channels = input.Channels;
            var collector = new Collector(rate, trimSilence, maxSeconds);
            input.Decode(collector);
            collected = collector.Finish();
        }
        if (collected.TooLong)
        {
            var max = maxSeconds.ToString("0.###", CultureInfo.InvariantCulture);
            refusal = new EditError(EditErrorKind.Limit, TooLong, trimSilence
                ? $"The audio of {source.Name} is longer than {max} s after the trim. A line can have at most {max} s. Cut the audio into shorter lines."
                : $"The audio of {source.Name} is longer than {max} s. A line can have at most {max} s. Cut the audio into shorter lines.");
            return null;
        }
        if (collected.Samples == null)
        {
            refusal = new EditError(EditErrorKind.InvalidValue, Silent, trimSilence
                ? $"The audio of {source.Name} is silent after the trim."
                : $"The audio of {source.Name} is silent.");
            return null;
        }

        var samples = Resampler.To(collected.Samples, rate, SampleRate);
        var gain = normalize ? LevelGain(samples) : 1;
        var pcm = new byte[samples.Length * 2];
        var clipped = collected.Clipped;
        for (var i = 0; i < samples.Length; i++)
        {
            var value = Math.Round(samples[i] * gain * 32768);
            if (value > short.MaxValue || value < short.MinValue)
            {
                clipped = true;
                value = Math.Clamp(value, short.MinValue, short.MaxValue);
            }
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)value);
        }
        var (peak, rms) = Levels(pcm);
        using var wav = new MemoryStream();
        AudioImporter.WritePcmWav(LdFormat.Mono16, SampleRate, pcm, wav);
        return new ImportedAudio(wav.ToArray(), samples.Length / (double)SampleRate, peak, rms, clipped,
            (int)Math.Round(collected.TrimmedSamples * 1000.0 / rate), rate, channels, source.Name, source.Sha256,
            source.Size, trimSilence, normalize);
    }

    /// <summary>
    /// The facts of an audio file that the decoder reads, or null with the refusal: <see cref="TooLarge"/> has the kind
    /// <see cref="EditErrorKind.Limit"/>, <see cref="Unreadable"/> has the kind <see cref="EditErrorKind.InvalidValue"/>.
    /// The decoder reads the whole file for the length. An import of a readable file can still refuse it, for example
    /// a silent file or a file that is too long.
    /// </summary>
    /// <param name="source">The input file.</param>
    /// <param name="refusal">Why the decoder cannot read the file, or null.</param>
    public static AudioFacts? Describe(AudioSource source, out EditError? refusal)
    {
        using var input = Open(source, out refusal);
        if (input == null)
            return null;
        return new AudioFacts(input.Format, input.Channels, input.Rate, input.Frames() / (double)input.Rate);
    }

    /// <summary>
    /// The facts and the levels of an audio file that the decoder reads, or null with the refusal of
    /// <see cref="Describe"/>. The decoder reads the whole file, so an agent can judge a line before or after its
    /// import.
    /// </summary>
    /// <param name="source">The audio file.</param>
    /// <param name="refusal">Why the decoder cannot read the file, or null.</param>
    public static AudioLevels? Measure(AudioSource source, out EditError? refusal)
    {
        using var input = Open(source, out refusal);
        if (input == null)
            return null;
        var meter = new Meter(input.Rate);
        input.Decode(meter);
        return meter.Finish(new AudioFacts(input.Format, input.Channels, input.Rate, meter.Count / (double)input.Rate));
    }

    /// <summary>
    /// The samples of an input file with 1 or 2 channels and a sample rate, or null with the refusal of
    /// <see cref="Import"/>. A WAV file with PCM or float samples goes to <see cref="WavInput"/>. Each other file goes to
    /// the engine decoder.
    /// </summary>
    private static Input? Open(AudioSource source, out EditError? refusal)
    {
        refusal = SizeProblem(source.Name, source.Size);
        if (refusal != null)
            return null;
        var wav = WavInput.Read(source, out refusal);
        if (wav != null || refusal != null)
            return wav;
        AudioDecoder decoder;
        try
        {
            decoder = new AudioDecoder(new MemoryStream(source.Bytes, false));
        }
        catch (Exception e)
        {
            refusal = UnreadableError(source.Name, DecoderReason(e.Message));
            return null;
        }
        if (decoder.Format is not (LdFormat.Mono8 or LdFormat.Mono16 or LdFormat.Stereo8 or LdFormat.Stereo16))
            refusal = UnreadableError(source.Name, "the file does not have 8-bit or 16-bit samples with 1 or 2 channels");
        else if (decoder.Frequency <= 0)
            refusal = UnreadableError(source.Name, "the file has no sample rate");
        if (refusal == null)
            return new DecoderInput(decoder);
        decoder.Dispose();
        return null;
    }

    /// <summary>The refusal of a file that is larger than <see cref="MaxInputBytes"/>, or null.</summary>
    public static EditError? SizeProblem(string name, long size) =>
        size <= MaxInputBytes
            ? null
            : new EditError(EditErrorKind.Limit, TooLarge,
                $"The file {name} has {(Math.Ceiling(size * 10 / (1024.0 * 1024)) / 10).ToString("0.0", CultureInfo.InvariantCulture)} MB. An audio file can have at most {MaxInputBytes / (1024 * 1024)} MB.");

    /// <summary>The refusal of a file name whose extension is not in <see cref="Extensions"/>, or null.</summary>
    public static EditError? ExtensionProblem(string name) =>
        Extensions.Contains(Path.GetExtension(name).ToLowerInvariant())
            ? null
            : UnreadableError(name, "its extension is not " + OrList(Extensions));

    /// <summary>The refusal of a file that OpenLancer cannot read, with the reason.</summary>
    /// <param name="name">The name of the file.</param>
    /// <param name="reason">The reason, which starts with a lowercase letter and has no period at the end.</param>
    public static EditError UnreadableError(string name, string reason) =>
        UnreadableError(name, reason, $"Give a {OrList(Array.ConvertAll(Formats, format => format.Kind))} file.");

    /// <summary>The refusal of a file that OpenLancer cannot read, with the reason and the advice.</summary>
    /// <param name="name">The name of the file.</param>
    /// <param name="reason">The reason, which starts with a lowercase letter and has no period at the end.</param>
    /// <param name="advice">What the user can do, in one or more sentences.</param>
    private static EditError UnreadableError(string name, string reason, string advice) =>
        new(EditErrorKind.InvalidValue, Unreadable, $"OpenLancer cannot read {name}: {reason}. {advice}");

    /// <summary>The texts as a list with "or" before the last one, for example "a, b or c".</summary>
    private static string OrList(IReadOnlyList<string> texts) =>
        string.Join(", ", texts.Take(texts.Count - 1)) + " or " + texts[^1];

    /// <summary>The reason of the engine decoder without its prefix, with a lowercase first letter.</summary>
    private static string DecoderReason(string message)
    {
        const string prefix = "ld_pcmstream_open failed: ";
        var reason = (message.StartsWith(prefix, StringComparison.Ordinal) ? message[prefix.Length..] : message)
            .Trim().TrimEnd('.', '!');
        if (reason.Length == 0)
            return "the decoder gives no reason";
        return char.ToLowerInvariant(reason[0]) + reason[1..];
    }

    /// <summary>The samples of an input file: from the engine decoder (<see cref="DecoderInput"/>) or from
    /// <see cref="WavInput"/>.</summary>
    private abstract class Input : IDisposable
    {
        /// <summary>The sample rate in Hz.</summary>
        public abstract int Rate { get; }

        /// <summary>1 or 2.</summary>
        public abstract int Channels { get; }

        /// <summary>The container and the codec, see <see cref="AudioFacts.Format"/>.</summary>
        public abstract string? Format { get; }

        /// <summary>Reads the next frame: the value of each channel from -1 to 1, and true for a value at full scale.
        /// Gives false at the end of the audio.</summary>
        protected abstract bool NextFrame(Span<double> values, Span<bool> full);

        /// <summary>Reads all samples into the sink, as mono values from -1 to 1, until the sink stops. Three samples
        /// in a row at full scale in one channel mark the sink as clipped.</summary>
        public void Decode(SampleSink sink)
        {
            Span<double> values = stackalloc double[Channels];
            Span<bool> full = stackalloc bool[Channels];
            Span<int> runs = stackalloc int[Channels];
            while (!sink.Stop && NextFrame(values, full))
            {
                double sum = 0;
                for (var c = 0; c < values.Length; c++)
                {
                    runs[c] = full[c] ? runs[c] + 1 : 0;
                    if (runs[c] >= 3)
                        sink.Clipped = true;
                    sum += values[c];
                }
                sink.Add((float)(sum / values.Length));
            }
        }

        /// <summary>Reads all frames and gives their number.</summary>
        public long Frames()
        {
            Span<double> values = stackalloc double[Channels];
            Span<bool> full = stackalloc bool[Channels];
            long count = 0;
            while (NextFrame(values, full))
                count++;
            return count;
        }

        public virtual void Dispose()
        {
        }
    }

    /// <summary>The samples of the engine decoder, with 8-bit or 16-bit samples in 1 or 2 channels.</summary>
    private sealed class DecoderInput(AudioDecoder decoder) : Input
    {
        private readonly bool sixteen = decoder.Format is LdFormat.Mono16 or LdFormat.Stereo16;
        private readonly byte[] buffer = new byte[64 * 1024];
        private int at;
        private int filled;

        public override int Rate => decoder.Frequency;

        public override int Channels { get; } = decoder.Format is LdFormat.Mono8 or LdFormat.Mono16 ? 1 : 2;

        /// <summary><c>wav</c> for PCM samples in a WAV file, <c>wav_mp3</c> for MP3 data in a WAV file, <c>mp3</c>,
        /// <c>ogg_vorbis</c> or <c>flac</c>. Null when the decoder does not give them.</summary>
        public override string? Format
        {
            get
            {
                if (!decoder.GetString(AudioProperty.Container, out var container) ||
                    !decoder.GetString(AudioProperty.Codec, out var codec))
                    return null;
                return codec == "pcm" || codec == container ? container : $"{container}_{codec}";
            }
        }

        protected override bool NextFrame(Span<double> values, Span<bool> full)
        {
            var sampleBytes = sixteen ? 2 : 1;
            var frameBytes = sampleBytes * values.Length;
            if (filled - at < frameBytes)
            {
                Array.Copy(buffer, at, buffer, 0, filled - at);
                filled -= at;
                at = 0;
                while (filled < frameBytes)
                {
                    var read = decoder.Read(buffer, filled, buffer.Length - filled);
                    if (read <= 0)
                        return false;
                    filled += read;
                }
            }
            for (var c = 0; c < values.Length; c++)
            {
                var p = at + c * sampleBytes;
                int raw = sixteen ? BitConverter.ToInt16(buffer, p) : buffer[p] - 128;
                full[c] = sixteen ? raw is short.MaxValue or short.MinValue : raw is 127 or -128;
                values[c] = sixteen ? raw / 32768.0 : raw / 128.0;
            }
            at += frameBytes;
            return true;
        }

        public override void Dispose() => decoder.Dispose();
    }

    /// <summary>The gain that sets the RMS level to <see cref="TargetRmsDb"/>, with the peak at most
    /// <see cref="PeakLimitDb"/>.</summary>
    private static double LevelGain(float[] samples)
    {
        double sum = 0, peak = 0;
        foreach (var s in samples)
        {
            sum += (double)s * s;
            peak = Math.Max(peak, Math.Abs(s));
        }
        var rms = Math.Sqrt(sum / samples.Length);
        if (rms <= 0 || peak <= 0)
            return 1;
        // The peak limit uses the 16-bit value below the limit, so the rounding of the samples cannot go above it.
        var peakLimit = Math.Floor(Math.Pow(10, PeakLimitDb / 20) * 32768) / 32768;
        return Math.Min(Math.Pow(10, TargetRmsDb / 20) / rms, peakLimit / peak);
    }

    /// <summary>The peak and the RMS level of 16-bit mono samples, in dB of full scale.</summary>
    private static (double Peak, double Rms) Levels(ReadOnlySpan<byte> pcm)
    {
        double sum = 0, peak = 0;
        var count = pcm.Length / 2;
        for (var i = 0; i < count; i++)
        {
            var s = BitConverter.ToInt16(pcm.Slice(i * 2, 2)) / 32768.0;
            sum += s * s;
            peak = Math.Max(peak, Math.Abs(s));
        }
        return (Db(peak), Db(count == 0 ? 0 : Math.Sqrt(sum / count)));
    }

    /// <summary>A level in dB of full scale. Silence gives -200 dB, so the value always has a number.</summary>
    private static double Db(double level) => level > 0 ? Math.Max(-200, 20 * Math.Log10(level)) : -200;

    /// <summary>
    /// Changes the sample rate with a windowed sinc filter (a Kaiser window). The filter stops at 95 percent of the
    /// lower of the two Nyquist frequencies, so a lower rate gets no alias tones.
    /// </summary>
    private static class Resampler
    {
        private const int Zeros = 16;
        private const int Steps = 512;
        private const double Beta = 8;
        private static readonly double[] Kernel = MakeKernel();

        public static float[] To(float[] input, int from, int to)
        {
            if (from == to)
                return input;
            var output = new float[(int)Math.Round(input.LongLength * (double)to / from)];
            var step = (double)from / to;
            var cutoff = 0.95 * Math.Min(1, (double)to / from);
            var reach = Zeros / cutoff;
            for (var n = 0; n < output.Length; n++)
            {
                var center = n * step;
                var first = Math.Max(0, (int)Math.Ceiling(center - reach));
                var last = Math.Min(input.Length - 1, (int)Math.Floor(center + reach));
                double sum = 0;
                for (var k = first; k <= last; k++)
                {
                    var at = Math.Abs(k - center) * cutoff * Steps;
                    var i = (int)at;
                    if (i < Kernel.Length - 1)
                        sum += input[k] * (Kernel[i] + (Kernel[i + 1] - Kernel[i]) * (at - i));
                }
                output[n] = (float)(sum * cutoff);
            }
            return output;
        }

        /// <summary>The kernel from 0 to <see cref="Zeros"/> zero crossings, in <see cref="Steps"/> steps for each
        /// crossing.</summary>
        private static double[] MakeKernel()
        {
            var kernel = new double[Zeros * Steps + 1];
            var scale = BesselI0(Beta);
            for (var i = 0; i < kernel.Length; i++)
            {
                var x = (double)i / Steps;
                var sinc = i == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
                var r = x / Zeros;
                kernel[i] = sinc * BesselI0(Beta * Math.Sqrt(Math.Max(0, 1 - r * r))) / scale;
            }
            kernel[^1] = 0;
            return kernel;
        }

        private static double BesselI0(double x)
        {
            double sum = 1, term = 1;
            for (var k = 1; term > 1e-12 * sum; k++)
            {
                term *= x / (2 * k) * (x / (2 * k));
                sum += term;
            }
            return sum;
        }
    }

    /// <summary>Takes the mono samples of <see cref="Input.Decode"/>.</summary>
    private abstract class SampleSink
    {
        /// <summary>True when a channel has a run of samples at full scale. <see cref="Input.Decode"/> sets it.</summary>
        public bool Clipped { get; set; }

        /// <summary>True when the sink needs no more samples. The decode then stops.</summary>
        public virtual bool Stop => false;

        public abstract void Add(float sample);
    }

    /// <summary>Measures the mono samples: the peak, the RMS level, and the silence at the start in parts of 10 ms, as
    /// the trim finds it (see <see cref="Collector"/>).</summary>
    private sealed class Meter(int rate) : SampleSink
    {
        private readonly double threshold = Math.Pow(10, SilenceDb / 10);
        private readonly int frameLength = Math.Max(1, rate * FrameMs / 1000);
        private double sum;
        private double peak;
        private double frameSum;
        private int frameCount;
        private long loudStart = -1;

        /// <summary>The number of mono samples.</summary>
        public long Count { get; private set; }

        public override void Add(float sample)
        {
            double value = sample;
            sum += value * value;
            peak = Math.Max(peak, Math.Abs(value));
            frameSum += value * value;
            Count++;
            if (++frameCount == frameLength)
                EndFrame();
        }

        public AudioLevels Finish(AudioFacts facts)
        {
            if (frameCount > 0)
                EndFrame();
            var silence = loudStart < 0 ? Count : loudStart;
            return new AudioLevels(facts, Db(peak), Db(Count == 0 ? 0 : Math.Sqrt(sum / Count)), Clipped,
                (int)Math.Round(silence * 1000.0 / rate));
        }

        private void EndFrame()
        {
            if (loudStart < 0 && frameSum / frameCount > threshold)
                loudStart = Count - frameCount;
            frameSum = 0;
            frameCount = 0;
        }
    }

    /// <summary>The kept mono samples at the input rate, or null when the audio is too long or no part is louder than
    /// <see cref="SilenceDb"/>.</summary>
    private sealed record Collected(float[]? Samples, long TrimmedSamples, bool Clipped, bool TooLong);

    /// <summary>
    /// Collects the mono samples in parts of 10 ms and finds the sound between the silence at the start and the end.
    /// The result starts <see cref="KeepMs"/> before the first loud part and ends <see cref="KeepMs"/> after the last
    /// loud part. The collector keeps only the samples that a result within the limit can use, so a long input does not
    /// fill the memory. A loud part after the limit proves that the result is too long, and the decode then stops.
    /// </summary>
    private sealed class Collector(int rate, bool trim, double maxSeconds) : SampleSink
    {
        private readonly int keep = trim ? rate * KeepMs / 1000 : 0;
        private readonly long max = (long)Math.Floor(maxSeconds * rate);
        private readonly double threshold = Math.Pow(10, SilenceDb / 10);
        private readonly List<float> kept = [];
        private readonly float[] frame = new float[Math.Max(1, rate * FrameMs / 1000)];
        private readonly Queue<float> before = new();
        private int frameCount;
        private long total;
        private long keptStart = -1;
        private long lastLoudEnd = -1;

        /// <summary>True when the result is longer than the limit. The decode then stops.</summary>
        public bool TooLong { get; private set; }

        public override bool Stop => TooLong;

        public override void Add(float sample)
        {
            frame[frameCount++] = sample;
            if (frameCount == frame.Length)
                EndFrame();
        }

        public Collected Finish()
        {
            if (frameCount > 0 && !TooLong)
                EndFrame();
            if (TooLong || lastLoudEnd < 0)
                return new Collected(null, 0, Clipped, TooLong);
            var count = (trim ? Math.Min(total, lastLoudEnd + keep) : total) - keptStart;
            return count > max
                ? new Collected(null, 0, Clipped, true)
                : new Collected(kept.GetRange(0, (int)count).ToArray(), total - count, Clipped, false);
        }

        private void EndFrame()
        {
            var start = total;
            double sum = 0;
            for (var i = 0; i < frameCount; i++)
                sum += (double)frame[i] * frame[i];
            total += frameCount;
            if (sum / frameCount > threshold)
            {
                if (keptStart < 0)
                {
                    keptStart = trim ? start - before.Count : 0;
                    if (trim)
                        kept.AddRange(before);
                    before.Clear();
                }
                lastLoudEnd = total;
            }
            if (!trim)
            {
                Append(frameCount);
                TooLong = total > max;
            }
            else if (keptStart < 0)
            {
                for (var i = 0; i < frameCount; i++)
                {
                    before.Enqueue(frame[i]);
                    if (before.Count > keep)
                        before.Dequeue();
                }
            }
            else
            {
                TooLong = lastLoudEnd - keptStart > max;
                // A result within the limit ends before keptStart + max, so the samples after that point are not
                // necessary.
                Append((int)Math.Clamp(keptStart + max - start, 0, frameCount));
            }
            frameCount = 0;
        }

        /// <summary>Keeps the first <paramref name="count"/> samples of the frame.</summary>
        private void Append(int count)
        {
            for (var i = 0; i < count; i++)
                kept.Add(frame[i]);
        }
    }
}
