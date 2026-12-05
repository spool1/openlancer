using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    private VoiceIndex? voices;

    /// <summary>The blocks of each voices file, for the W state of the file that gave them.</summary>
    private readonly Dictionary<string, VoiceFile> voiceFiles = new(VfsPath.Comparer);

    /// <summary>The leaf names of each bank of the lower layer, or the reason why they do not read. The lower layer does
    /// not change in a session, so the session reads each bank once.</summary>
    private readonly Dictionary<string, (IReadOnlyList<string>? Leaves, string? Problem)> lowerBanks =
        new(VfsPath.Comparer);

    /// <summary>The voices of W and the voice of each mission speaker and comm line (see <see cref="VoiceIndex"/>).
    /// The session makes a new index for each <see cref="CacheRevision"/>.</summary>
    internal VoiceIndex Voices =>
        voices is { } known && known.Revision == CacheRevision ? known : voices = new VoiceIndex(this, CacheRevision);

    /// <summary>The number of banks of the lower layer that the session read, for the tests.</summary>
    internal int LowerBankReads { get; private set; }

    /// <summary>The blocks of a voices file for a W state of the file. Reads the sections again only when the state
    /// changed.</summary>
    internal VoiceFile VoiceFile(FileTable table)
    {
        if (voiceFiles.TryGetValue(table.Path, out var known) && ReferenceEquals(known.Table, table))
            return known;
        known = Audio.VoiceFile.Read(table);
        voiceFiles[table.Path] = known;
        return known;
    }

    /// <summary>
    /// The bank at an install path as W has it. A bank of the active mod comes from its binary file (see
    /// <see cref="AssetBytes"/>), also an unsaved one. The session reads only the header, the node block and the string
    /// block of a bank of the lower layer, once for each bank.
    /// </summary>
    /// <param name="path">An install path in normal form.</param>
    internal VoiceBank VoiceBank(string path)
    {
        if (IsActiveModFile(path))
        {
            var unsaved = modAssets.TryGetValue(path, out var document) && document.HasChanges;
            byte[]? bytes;
            try
            {
                bytes = AssetBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new VoiceBank(path, true, [], Unreadable(e), unsaved);
            }
            if (bytes == null)
                return new VoiceBank(path, false, [], null, unsaved);
            using var stream = new MemoryStream(bytes, false);
            var leaves = VoiceBankFormat.ReadLeafNames(stream, out var reason);
            return new VoiceBank(path, true, leaves ?? [], reason, unsaved);
        }
        if (!LowerFiles.FileExists(path))
            return new VoiceBank(path, false, [], null, false);
        if (!lowerBanks.TryGetValue(path, out var lowerBank))
        {
            LowerBankReads++;
            try
            {
                using var stream = LowerFiles.Open(path);
                var leaves = VoiceBankFormat.ReadLeafNames(stream, out var reason);
                lowerBank = (leaves, reason);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lowerBank = (null, Unreadable(e));
            }
            lowerBanks[path] = lowerBank;
        }
        return new VoiceBank(path, true, lowerBank.Leaves ?? [], lowerBank.Problem, false);
    }

    private static string Unreadable(Exception e) => "The editor could not read the bank: " + e.Message;

    /// <summary>True when the active mod has a file at an install path, or a command made, changed or deleted a binary
    /// file of the active mod there. Then the file of W at the path comes from the active mod.</summary>
    /// <param name="path">An install path in normal form.</param>
    internal bool IsActiveModFile(string path) =>
        ActiveMod is { } active && (modAssets.ContainsKey(path) || active.Files.ContainsKey(path));

    /// <summary>The install paths of <see cref="IsActiveModFile"/>: the files of the active mod and the binary files
    /// that the session opened.</summary>
    internal IEnumerable<string> ActiveModFiles() =>
        ActiveMod is { } active ? active.Files.Keys.Concat(modAssets.Keys).Distinct(VfsPath.Comparer) : [];
}
