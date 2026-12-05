using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.IO;
using OpenLancer.Data.Overlay;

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

    /// <summary>The files of the base folder without mods (B) that the voice data of the base game reads. B does not
    /// change in a session, so the session reads each file once.</summary>
    private readonly Dictionary<string, IReadOnlyList<Section>?> baseVoiceSections = new(VfsPath.Comparer);

    /// <summary>The comm lines of each voice of the base game, or null before the first use.</summary>
    private IReadOnlyDictionary<uint, IReadOnlySet<uint>>? baseVoiceLines;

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

    /// <summary>
    /// The voice data of the base folder without mods (B) for the base-game runs of the mission checks (decision D551),
    /// or null when it is the same as the voice data of W. Only a file that a mod changes can change the voice data: the
    /// <c>NewCharacter.ini</c> of the player voice, a system file, or a voices file. So a profile without mods reads no
    /// file. The base game keeps the heads of W.
    /// </summary>
    /// <param name="current">The voice data of W.</param>
    /// <param name="modOf">Gives the last mod that changes a file.</param>
    private VoiceFacts? BaseVoiceFacts(FileSystem baseFiles, VoiceFacts current, Func<string, string?> modOf)
    {
        if (EditView.Mods.Count == 0)
            return null;
        IReadOnlyList<Section>? Sections(string path)
        {
            if (!baseVoiceSections.TryGetValue(path, out var sections))
                baseVoiceSections[path] = sections = DataLists.BaseSections(baseFiles, path);
            return sections;
        }

        var player = current.PlayerVoice;
        string? playerMod = null;
        if (DataPath(VoiceIndex.NewCharacterFile) is { } newCharacter && modOf(newCharacter) is { } characterMod &&
            VoiceIndex.PlayerVoiceOf(Sections(newCharacter)) is var basePlayer && !SameVoice(basePlayer, player))
            (player, playerMod) = (basePlayer, characterMod);

        var objects = new Dictionary<string, string?>(current.Objects, StringComparer.OrdinalIgnoreCase);
        var objectMods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var systems = Systems.Files.Select(p => (Path: p, Mod: modOf(p))).Where(p => p.Mod != null)
            .ToDictionary(p => p.Path, p => p.Mod!, VfsPath.Comparer);
        if (systems.Count > 0)
        {
            // The first object of a nickname in each changed system file. A nickname in two files is rare, so the
            // compare does not follow the file order of the game for it.
            var inW = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in Nicknames.All.Where(n => !n.IsZone))
            {
                if (systems.TryGetValue(name.Section.Path, out var mod))
                    inW.TryAdd(name.Name, mod);
            }
            var inBase = new Dictionary<string, (string? Voice, string Mod)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, mod) in systems)
            {
                foreach (var section in Sections(path)?.Where(s => s.Name.Equals("Object", StringComparison.OrdinalIgnoreCase)) ?? [])
                {
                    if (ItemIndex.First(section, "nickname") is { } nickname)
                        inBase.TryAdd(nickname.Trim(), (SpeakerVoices.Value(section, "voice"), mod));
                }
            }
            foreach (var (name, (voice, mod)) in inBase)
            {
                if (!current.TryObjectVoice(name, out var now) || !SameVoice(now, voice))
                    (objects[name], objectMods[name]) = (voice, mod);
            }
            foreach (var (name, mod) in inW.Where(p => !inBase.ContainsKey(p.Key)))
            {
                objects.Remove(name);
                objectMods[name] = mod;
            }
        }

        var lines = current.Lines;
        var lineMods = new Dictionary<uint, string>();
        var paths = DataFiles.Paths(VoicesRole);
        var basePaths = Sections(ModOverlay.FreelancerIniPath) is { } ini
            ? DataPaths.Entries(ini).Where(e => e.Name.Equals(VoicesRole, StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Path).Distinct(VfsPath.Comparer).ToList()
            : [];
        var changedFiles = paths.Concat(basePaths).Distinct(VfsPath.Comparer).Select(p => (Path: p, Mod: modOf(p)))
            .Where(p => p.Mod != null).ToList();
        if (changedFiles.Count > 0 || !paths.SequenceEqual(basePaths, VfsPath.Comparer))
        {
            baseVoiceLines ??= VoiceFacts.MergeLines(basePaths.Select(p => Sections(p) is { } sections
                ? Audio.VoiceFile.ReadBlocks(p, sections)
                : []));
            // The mod of each voice that a changed voices file names, in load order.
            var mods = new Dictionary<uint, string>();
            foreach (var (path, mod) in changedFiles)
            {
                var blocks = (Lists.TableOf(path) is { } table ? VoiceFile(table).Blocks : [])
                    .Concat(Sections(path) is { } sections ? Audio.VoiceFile.ReadBlocks(path, sections) : []);
                foreach (var block in blocks.Where(b => b.Name.Length > 0))
                    mods[FLHash.CreateID(block.Name)] = mod!;
            }
            foreach (var voice in current.Lines.Keys.Union(baseVoiceLines.Keys))
            {
                if (current.Lines.TryGetValue(voice, out var now) && baseVoiceLines.TryGetValue(voice, out var before) &&
                    now.SetEquals(before))
                    continue;
                if (mods.TryGetValue(voice, out var mod))
                    lineMods[voice] = mod;
            }
            if (lineMods.Count > 0)
                lines = baseVoiceLines;
        }

        return playerMod == null && objectMods.Count == 0 && lineMods.Count == 0
            ? null
            : current.WithBase(player, objects, lines, new VoiceChanges(playerMod, objectMods, lineMods));
    }

    /// <summary>True when two voice values name the same voice, as the game finds a voice by the FLHash of its
    /// name.</summary>
    private static bool SameVoice(string? a, string? b) =>
        a == null || b == null ? a == b : SpeakerVoices.IsVoice(a, b);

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
