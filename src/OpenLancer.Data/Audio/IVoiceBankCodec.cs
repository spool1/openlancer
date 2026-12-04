using System.Collections.Generic;

namespace OpenLancer.Data.Audio;

/// <summary>A leaf of a voice bank: its name and the WAV bytes of its line.</summary>
/// <param name="Name">The leaf name, for example <c>0x8F3A21C4</c> (see <see cref="VoiceBankFormat.LeafName(string)"/>).</param>
/// <param name="Wav">The bytes of the WAV file of the line.</param>
public sealed record VoiceBankLeaf(string Name, byte[] Wav);

/// <summary>
/// Reads and writes the bytes of a flat voice bank (see <see cref="VoiceBankFormat"/>). The voice plans take a codec,
/// because the UTF writer of the engine is in the runtime. The runtime gives the codec of the engine.
/// </summary>
public interface IVoiceBankCodec
{
    /// <summary>The leaves of a flat bank, in file order. Null with the reason when the bank does not read.</summary>
    IReadOnlyList<VoiceBankLeaf>? Read(byte[] bank, out string? reason);

    /// <summary>The bytes of a flat bank with these leaves, in this order. Null with the reason when the leaves cannot
    /// make a bank that the game reads, for example an empty list.</summary>
    byte[]? Write(IReadOnlyList<VoiceBankLeaf> leaves, out string? reason);
}
