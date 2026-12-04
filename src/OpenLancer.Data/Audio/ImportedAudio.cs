using OpenLancer.Data.IO;

namespace OpenLancer.Data.Audio;

/// <summary>
/// An audio file that the user gives to an import: its name, its bytes and their SHA-256. The audit line of an agent
/// call keeps the hash and the size, so a replay can find a file that changed after the call.
/// </summary>
/// <param name="Name">The name of the file in messages, for example <c>vane_01.ogg</c>.</param>
/// <param name="Bytes">The content of the file.</param>
/// <param name="Sha256">The SHA-256 of <paramref name="Bytes"/>, in lowercase hex.</param>
public sealed record AudioSource(string Name, byte[] Bytes, string Sha256)
{
    /// <summary>The size of the file in bytes.</summary>
    public long Size => Bytes.LongLength;

    /// <summary>A source with the hash of its bytes.</summary>
    public static AudioSource Of(string name, byte[] bytes) => new(name, bytes, ContentHash.Of(bytes));
}

/// <summary>
/// The result of an audio import, which a voice plan takes: a 16-bit PCM WAV file, mono, at 22,050 Hz, and the numbers
/// of the take, so an agent can judge it. The numbers describe <paramref name="Wav"/>, except the input values.
/// </summary>
/// <param name="Wav">The bytes of the WAV file.</param>
/// <param name="Seconds">The length of the audio.</param>
/// <param name="PeakDb">The highest sample, in dB of full scale.</param>
/// <param name="RmsDb">The RMS level of all samples, in dB of full scale.</param>
/// <param name="Clipped">True when the input has a run of samples at full scale, or when the import had to cut samples
/// at full scale. Both are signs of distortion.</param>
/// <param name="TrimmedMs">The milliseconds of silence that the trim removed at the start and the end.</param>
/// <param name="InputRate">The sample rate of the input, in Hz.</param>
/// <param name="InputChannels">The channels of the input: 1 or 2.</param>
/// <param name="SourceName">The name of the input file.</param>
/// <param name="SourceSha256">The SHA-256 of the input file, in lowercase hex.</param>
/// <param name="SourceSize">The size of the input file in bytes.</param>
/// <param name="TrimSilence">True when the import removed the silence at the start and the end.</param>
/// <param name="Normalize">True when the import set the level of the audio.</param>
public sealed record ImportedAudio(
    byte[] Wav,
    double Seconds,
    double PeakDb,
    double RmsDb,
    bool Clipped,
    int TrimmedMs,
    int InputRate,
    int InputChannels,
    string SourceName,
    string SourceSha256,
    long SourceSize,
    bool TrimSilence,
    bool Normalize);
