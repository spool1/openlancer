using System;
using System.Buffers.Binary;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing.Commands;

namespace OpenLancer.Runtime.Audio;

public static partial class AudioImport
{
    /// <summary>
    /// The samples of a WAV file with PCM or float samples. The engine decoder reads only 8-bit and 16-bit PCM samples
    /// in the short form of the format chunk. This reader also reads 24-bit and 32-bit PCM samples, 32-bit and 64-bit
    /// float samples and the extensible form of the format chunk. Audio programs and speech services often write these
    /// forms.
    /// </summary>
    private sealed class WavInput : Input
    {
        private const ushort PcmTag = 1;
        private const ushort FloatTag = 3;
        private const ushort Mp3Tag = 0x55;
        private const ushort ExtensibleTag = 0xFFFE;

        private const string ExportAdvice = "Export it as 16-bit PCM WAV or as FLAC.";

        /// <summary>The sub-format GUID of the extensible form after its first two bytes, which hold the format
        /// tag.</summary>
        private static ReadOnlySpan<byte> GuidTail =>
            [0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71];

        private readonly byte[] bytes;
        private readonly int start;
        private readonly int frames;
        private readonly int sampleBytes;
        private readonly bool isFloat;
        private int frame;

        private WavInput(byte[] bytes, int start, int frames, int rate, int channels, int sampleBytes, bool isFloat)
        {
            this.bytes = bytes;
            this.start = start;
            this.frames = frames;
            Rate = rate;
            Channels = channels;
            this.sampleBytes = sampleBytes;
            this.isFloat = isFloat;
        }

        public override int Rate { get; }

        public override int Channels { get; }

        public override string Format => "wav";

        /// <summary>
        /// The reader of a WAV file with PCM or float samples, or null. With null, <paramref name="refusal"/> tells why
        /// OpenLancer cannot read the WAV file. A null refusal means that the engine decoder reads the file: it is not a
        /// WAV file, it has MP3 data, or it has no format chunk.
        /// </summary>
        public static WavInput? Read(AudioSource source, out EditError? refusal)
        {
            refusal = null;
            var data = source.Bytes;
            if (data.Length < 12 || !data.AsSpan(0, 4).SequenceEqual("RIFF"u8) ||
                !data.AsSpan(8, 4).SequenceEqual("WAVE"u8))
                return null;
            int format = -1, formatSize = 0, samples = -1, samplesSize = 0;
            for (long at = 12; at + 8 <= data.Length && (format < 0 || samples < 0);)
            {
                var id = data.AsSpan((int)at, 4);
                var body = (int)at + 8;
                var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)at + 4)),
                    (uint)(data.Length - body));
                if (id.SequenceEqual("fmt "u8) && format < 0)
                    (format, formatSize) = (body, size);
                else if (id.SequenceEqual("data"u8) && samples < 0)
                    (samples, samplesSize) = (body, size);
                at = body + (long)size + (size & 1);
            }
            if (format < 0 || formatSize < 16)
                return null;
            var tag = U16(data, format);
            var channels = U16(data, format + 2);
            var rate = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(format + 4));
            var bits = U16(data, format + 14);
            if (tag == ExtensibleTag && formatSize >= 40 && data.AsSpan(format + 26, 14).SequenceEqual(GuidTail))
                tag = U16(data, format + 24);
            if (tag == Mp3Tag)
                return null;
            if (tag is not (PcmTag or FloatTag))
                refusal = UnreadableError(source.Name,
                    "the WAV file has compressed audio that OpenLancer does not read", ExportAdvice);
            else if (channels is not (1 or 2))
                refusal = UnreadableError(source.Name, $"the file has {channels} channels",
                    "Export it with 1 or 2 channels.");
            else if (tag == PcmTag ? bits is not (8 or 16 or 24 or 32) : bits is not (32 or 64))
                refusal = UnreadableError(source.Name,
                    $"the file has {bits}-bit {(tag == PcmTag ? "" : "float ")}samples", ExportAdvice);
            else if (rate <= 0)
                refusal = UnreadableError(source.Name, "the file has no sample rate");
            else if (samples < 0)
                refusal = UnreadableError(source.Name, "the file has no data chunk");
            if (refusal != null)
                return null;
            var frameBytes = channels * bits / 8;
            return new WavInput(data, samples, samplesSize / frameBytes, rate, channels, bits / 8, tag == FloatTag);
        }

        protected override bool NextFrame(Span<double> values, Span<bool> full)
        {
            if (frame >= frames)
                return false;
            var at = start + frame * values.Length * sampleBytes;
            for (var c = 0; c < values.Length; c++, at += sampleBytes)
                (values[c], full[c]) = Sample(at);
            frame++;
            return true;
        }

        /// <summary>The value of the sample at <paramref name="at"/> from -1 to 1, and true when it is at full scale. A
        /// float value outside -1 to 1 becomes -1 or 1.</summary>
        private (double Value, bool Full) Sample(int at)
        {
            var span = bytes.AsSpan(at, sampleBytes);
            if (isFloat)
            {
                var value = sampleBytes == 4
                    ? BinaryPrimitives.ReadSingleLittleEndian(span)
                    : BinaryPrimitives.ReadDoubleLittleEndian(span);
                if (double.IsNaN(value))
                    return (0, false);
                return (Math.Clamp(value, -1, 1), Math.Abs(value) >= 1);
            }
            int raw;
            int max;
            switch (sampleBytes)
            {
                case 1:
                    raw = span[0] - 128;
                    max = sbyte.MaxValue;
                    break;
                case 2:
                    raw = BinaryPrimitives.ReadInt16LittleEndian(span);
                    max = short.MaxValue;
                    break;
                case 3:
                    raw = (span[0] | (span[1] << 8) | (span[2] << 16)) << 8 >> 8;
                    max = 0x7FFFFF;
                    break;
                default:
                    raw = BinaryPrimitives.ReadInt32LittleEndian(span);
                    max = int.MaxValue;
                    break;
            }
            return (raw / (max + 1.0), raw == max || raw == -max - 1);
        }

        private static ushort U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
    }
}
