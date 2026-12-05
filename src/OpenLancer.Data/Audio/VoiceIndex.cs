using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;

namespace OpenLancer.Data.Audio;

/// <summary>The face of a voice in the comm window, from the <c>script</c> lines of its <c>[Voice]</c>.</summary>
internal enum VoiceFace
{
    /// <summary>The <c>[Voice]</c> has no <c>script</c> line.</summary>
    None,

    /// <summary>A <c>script</c> line names the male head animation (<c>SC_MLHEAD...</c>).</summary>
    Male,

    /// <summary>A <c>script</c> line names the female head animation (<c>SC_FMHEAD...</c>).</summary>
    Female,

    /// <summary>The <c>script</c> lines name another animation, or both heads.</summary>
    Other,
}

/// <summary>Why the game drops a section of a voices file.</summary>
internal enum VoiceDropKind
{
    /// <summary>An earlier <c>[Voice]</c> has the nickname or its FLHash. The game drops the lines of this one.</summary>
    RepeatedVoice,

    /// <summary>The <c>extend</c> value names no earlier voice. The game drops the lines.</summary>
    UnknownExtend,

    /// <summary>An earlier line of the voice has the name or its FLHash. The game keeps the first line.</summary>
    RepeatedLine,

    /// <summary>A <c>[Sound]</c> before the first <c>[Voice]</c> of its file, or a <c>[Voice]</c> without a nickname
    /// and without <c>extend</c>. The game finds no voice for these lines.</summary>
    NoVoice,
}

/// <summary>A section of a voices file that the game drops.</summary>
/// <param name="Kind">Why the game drops the section.</param>
/// <param name="Section">The <c>[Voice]</c> or the <c>[Sound]</c>.</param>
/// <param name="Name">The voice name of a <c>[Voice]</c>, the line name of a <c>[Sound]</c>, or an empty text.</param>
internal sealed record VoiceDrop(VoiceDropKind Kind, SectionRef Section, string Name);

/// <summary>One comm line of a voice: a <c>[Sound]</c> of a voices file.</summary>
/// <param name="Name">The <c>msg</c> value.</param>
/// <param name="Hash">The FLHash of the name. The mission lines and the bank leaves find the line by it.</param>
/// <param name="Section">The <c>[Sound]</c>.</param>
/// <param name="Attenuation">The <c>attenuation</c> value in dB, or null without a whole number.</param>
/// <param name="File">The loose file of the line, relative to the data folder, or null. The game uses it only for a
/// voice without a bank.</param>
internal sealed record VoiceLine(string Name, uint Hash, SectionRef Section, int? Attenuation, string? File);

/// <summary>The bank of a voice, <c>DATA\AUDIO\&lt;nickname&gt;.utf</c>, as W has it.</summary>
internal sealed class VoiceBank
{
    private readonly HashSet<uint> hashes;

    internal VoiceBank(string path, bool exists, IReadOnlyList<string> leaves, string? problem, bool unsaved)
    {
        Path = path;
        Exists = exists;
        Leaves = leaves;
        Problem = problem;
        Unsaved = unsaved;
        hashes = leaves.Select(VoiceBankFormat.LeafHash).OfType<uint>().ToHashSet();
    }

    /// <summary>The install path of the bank.</summary>
    public string Path { get; }

    /// <summary>True when W has the file. Then the game reads each line of the voice from the bank.</summary>
    public bool Exists { get; }

    /// <summary>The leaf names of the bank, in file order. Empty when the bank does not exist or has a
    /// <see cref="Problem"/>.</summary>
    public IReadOnlyList<string> Leaves { get; }

    /// <summary>Why the game cannot read the bank: its header does not pass the rules of the game, or its blocks do not
    /// read. Null for a valid bank and for a bank that does not exist.</summary>
    public string? Problem { get; }

    /// <summary>True when the bank of the active mod has an edit that is not saved.</summary>
    public bool Unsaved { get; }

    /// <summary>True when the bank has a leaf for a line hash: the <c>0x</c> form or the plain line name.</summary>
    public bool HasLeaf(uint hash) => hashes.Contains(hash);
}

/// <summary>One voice of the voices files, after the rules of the game.</summary>
internal sealed class Voice
{
    private readonly Dictionary<uint, VoiceLine> byHash;
    private readonly Lazy<VoiceBank?> bank;

    internal Voice(string nickname, SectionRef section, IReadOnlyList<SectionRef> extends, IReadOnlyList<VoiceLine> lines,
        string? bankPath, Func<string, VoiceBank> readBank, ValueOrigin origin, string? modId, VoiceFace face)
    {
        Nickname = nickname;
        Section = section;
        Extends = extends;
        Lines = lines;
        BankPath = bankPath;
        Origin = origin;
        ModId = modId;
        Face = face;
        byHash = lines.ToDictionary(l => l.Hash);
        bank = new Lazy<VoiceBank?>(() => bankPath == null ? null : readBank(bankPath));
    }

    /// <summary>The nickname as the defining <c>[Voice]</c> writes it.</summary>
    public string Nickname { get; }

    /// <summary>The <c>[Voice]</c> with the nickname that defines the voice.</summary>
    public SectionRef Section { get; }

    /// <summary>The <c>[Voice]</c> sections with <c>extend</c> that add lines to the voice, in load order.</summary>
    public IReadOnlyList<SectionRef> Extends { get; }

    /// <summary>The lines that the game keeps, in load order.</summary>
    public IReadOnlyList<VoiceLine> Lines { get; }

    /// <summary>The install path of the bank, <c>DATA\AUDIO\&lt;nickname&gt;.utf</c>. Null when the nickname cannot be
    /// part of an install path.</summary>
    public string? BankPath { get; }

    /// <summary>The bank as W has it, or null without <see cref="BankPath"/>. The index reads it at the first
    /// use.</summary>
    public VoiceBank? Bank => bank.Value;

    /// <summary>The layer that gives the defining <c>[Voice]</c>.</summary>
    public ValueOrigin Origin { get; }

    /// <summary>The mod of a voice of a mod, else null.</summary>
    public string? ModId { get; }

    /// <summary>The face of the voice in the comm window.</summary>
    public VoiceFace Face { get; }

    /// <summary>The line with a name, or with its FLHash, or null.</summary>
    public VoiceLine? Line(string name) => byHash.GetValueOrDefault(FLHash.CreateID(name));
}

/// <summary>
/// The voices of W and the voice of each mission speaker and comm line (shared code SH11 of the content plan). The
/// index reads W of each voices file in load order, also a new voices file of the active mod before its save. It
/// applies the rules of the game: the first <c>[Voice]</c> with a nickname wins, and a second one drops its lines. An
/// <c>extend</c> of an unknown voice drops its lines. The first line with a name in a voice wins.
/// </summary>
/// <remarks>The session makes one index for each <see cref="EditSession.CacheRevision"/>. The index merges the voices
/// files at the first call that needs all voices. It reads a bank only when a caller asks for it. So use an index only
/// at its revision: get it again from <see cref="EditSession.Voices"/> after a change of W.</remarks>
internal sealed class VoiceIndex : ISpeakerFacts
{
    /// <summary>The voice of the player when <c>NewCharacter.ini</c> gives none, as in a new retail game.</summary>
    public const string PlayerFallbackVoice = "trent_voice";

    /// <summary>The file of the new player, relative to the data folder. Its <c>[Pilot] voice</c> is the voice of the
    /// player.</summary>
    internal const string NewCharacterFile = @"CHARACTERS\NewCharacter.ini";

    private readonly EditSession session;
    private readonly Lazy<Merged> merged;

    internal VoiceIndex(EditSession session, int revision)
    {
        this.session = session;
        Revision = revision;
        merged = new Lazy<Merged>(Merge);
    }

    /// <summary>The <see cref="EditSession.CacheRevision"/> of the index.</summary>
    internal int Revision { get; }

    /// <summary>The voices, in load order.</summary>
    public IReadOnlyList<Voice> Voices => merged.Value.Voices;

    /// <summary>The sections that the game drops, in load order.</summary>
    public IReadOnlyList<VoiceDrop> Drops => merged.Value.Drops;

    /// <summary>The voice with a nickname, or with its FLHash, as the game finds a voice. Null when no voice has
    /// it.</summary>
    public Voice? Find(string nickname) => merged.Value.ByHash.GetValueOrDefault(FLHash.CreateID(nickname));

    /// <summary>The voice that a <c>[Voice]</c> section of a voices file defines. Null for an <c>extend</c> section, for
    /// a section that the game drops and for a section of another type or file. Only such a section merges the
    /// voices.</summary>
    public Voice? DefinedAt(SectionRef section) =>
        Is(section.Id.Type, "Voice") && session.IsVoicesFile(section.Path) &&
        merged.Value.BySection.GetValueOrDefault(section) is { Line: null } at
            ? at.Voice
            : null;

    /// <summary>The comm line that a <c>[Sound]</c> or <c>[VoiceSound]</c> section of a voices file gives, with its
    /// voice. Null for a section that the game drops, for example the second line with a name in a voice, and for a
    /// section of another type or file. Only such a section merges the voices.</summary>
    public (Voice Voice, VoiceLine Line)? LineAt(SectionRef section) =>
        (Is(section.Id.Type, "Sound") || Is(section.Id.Type, "VoiceSound")) && session.IsVoicesFile(section.Path) &&
        merged.Value.BySection.GetValueOrDefault(section) is { Line: { } line } at
            ? (at.Voice, line)
            : null;

    /// <summary>
    /// The voice name of the <c>[Voice]</c> before a section of a voices file: its <c>extend</c> value, else its
    /// nickname. Null for a section before the first <c>[Voice]</c>. The data list of the comm lines shows it.
    /// </summary>
    /// <param name="table">The sections of the voices file, as the lists read them.</param>
    /// <param name="index">The index of the section in the table.</param>
    internal string? VoiceOf(FileTable table, int index) => session.VoiceFile(table).OwnerAt[index];

    /// <summary>
    /// The voice of a mission speaker, as the game finds the speaker (see <see cref="SpeakerVoices.Of"/>):
    /// <c>Player</c> talks with the <c>[Pilot] voice</c> of <c>NewCharacter.ini</c> in W, or with
    /// <see cref="PlayerFallbackVoice"/>. Null for a speaker without a voice, for example a loot or a name that the game
    /// does not find.
    /// </summary>
    /// <param name="script">The mission script of the speaker.</param>
    /// <param name="label">The speaker value of the mission line.</param>
    public string? SpeakerVoice(MissionDocument script, string label) => SpeakerVoices.Of(this, script, label).Voice;

    /// <summary>
    /// The voice of one comm line of a mission script (see <see cref="SpeakerVoices.LineVoice"/>).
    /// <c>Act_SendComm</c> uses its voice value when the line has a head that resolves to a head of the body parts (not
    /// <c>NO_HEAD</c>), else the voice of the sender. <c>Act_EtherComm</c> uses its voice value. A <c>[Dialog]</c> row
    /// uses the voice of its speaker. Null for another line and for a line without a voice.
    /// </summary>
    /// <param name="script">The mission script of the line.</param>
    /// <param name="line">The line.</param>
    public string? LineVoice(MissionDocument script, MissionLine line) => SpeakerVoices.LineVoice(this, script, line);

    /// <summary>
    /// True when the comm line value of a mission line names a line of a voice. A line that sends a comm line names the
    /// line of its own voice (see <see cref="LineVoice"/>). The game finds the line that another line waits for, for
    /// example <c>Cnd_CommComplete</c>, by its name only. So such a line names the line of each voice that its script
    /// sends the line with.
    /// </summary>
    /// <param name="script">The mission script of the line.</param>
    /// <param name="line">The line, with the spec of its key.</param>
    /// <param name="voice">The nickname of the voice.</param>
    public bool NamesLineOf(MissionDocument script, MissionLine line, string voice)
    {
        if (SpeakerVoices.Sends(line))
            return SpeakerVoices.IsVoice(LineVoice(script, line), voice);
        if (SpeakerVoices.CommLineOf(line) is not { } name)
            return false;
        var schema = MissionSchema.Retail;
        foreach (var section in script.Sections)
        {
            for (var i = 0; i < section.Section.Count; i++)
            {
                var other = MissionLine.Of(section, i, schema, schema.Section(section.Type));
                if (SpeakerVoices.Sends(other) && SpeakerVoices.CommLineOf(other) is { } sent && Is(sent, name) &&
                    SpeakerVoices.IsVoice(LineVoice(script, other), voice))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// True when the game finds audio for a line of a voice: the bank of the voice has a leaf for the line. A voice
    /// without a bank plays the loose file of its line when a layer has the file.
    /// </summary>
    public bool Playable(Voice voice, VoiceLine line)
    {
        if (voice.Bank is { Exists: true } bank)
            return bank.HasLeaf(line.Hash);
        return line.File is { } file && session.DataPath(file) is { } path && session.HasFile(path);
    }

    /// <summary>
    /// A copy of the voice data of W for the worker of the mission checks: the voice of the player, the voice of each
    /// object of the systems, the heads, and the comm lines of each voice. It reads no bank.
    /// </summary>
    /// <param name="objects">The voice of each object of the systems, or null, by its nickname without letter case (see
    /// <see cref="SpeakerVoices.ObjectVoice"/>). The snapshot of the mission checks reads the objects once for all
    /// its parts.</param>
    internal VoiceFacts Facts(IReadOnlyDictionary<string, string?> objects)
    {
        var heads = (session.Lists.List("head")?.Entries.Select(e => e.Value.Trim()) ?? [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lines = Voices.ToDictionary(v => FLHash.CreateID(v.Nickname),
            v => (IReadOnlySet<uint>)v.Lines.Select(l => l.Hash).ToHashSet());
        return new VoiceFacts(PlayerVoice, objects, heads, lines);
    }

    /// <summary>The voice of the player: the first <c>[Pilot] voice</c> of <c>NewCharacter.ini</c> in W.</summary>
    public string PlayerVoice
    {
        get
        {
            var sections = session.DataPath(NewCharacterFile) is { } path ? session.WorkingSections(path) : null;
            return PlayerVoiceOf(sections);
        }
    }

    bool ISpeakerFacts.TryObjectVoice(string name, out string? voice)
    {
        var found = session.Nicknames.Find(name.Trim(), zone: false);
        voice = found != null && session.Get(found.Section) is { } view ? SpeakerVoices.ObjectVoice(view) : null;
        return found != null;
    }

    bool ISpeakerFacts.IsHead(string name) => session.Lists.List("head")?.Find(name.Trim()) != null;

    /// <summary>The voice of the player in the sections of <c>NewCharacter.ini</c>: the first <c>[Pilot] voice</c>, or
    /// <see cref="PlayerFallbackVoice"/>.</summary>
    internal static string PlayerVoiceOf(IReadOnlyList<Section>? newCharacter) =>
        newCharacter?.Where(s => Is(s.Name, "Pilot")).Select(s => SpeakerVoices.Value(s, "voice"))
            .FirstOrDefault(v => v != null)
        ?? PlayerFallbackVoice;

    private static bool Is(string a, string b) => a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Merges the voices files in load order with the rules of the game.</summary>
    private Merged Merge()
    {
        var result = new Merged();
        var builders = new Dictionary<uint, Builder>();
        foreach (var path in session.DataFiles.Paths(EditSession.VoicesRole))
        {
            if (session.Lists.TableOf(path) is not { } table)
                continue;
            var part = session.VoiceFile(table);
            foreach (var block in part.Blocks)
            {
                if (Target(result, builders, table, block) is not { } target)
                    continue;
                foreach (var line in block.Lines)
                {
                    if (target.Hashes.Add(line.Hash))
                    {
                        target.Lines.Add(line);
                        continue;
                    }
                    result.Drops.Add(new VoiceDrop(VoiceDropKind.RepeatedLine, line.Section, line.Name));
                    // The game keeps the first line, but it files each file value under the line name. So the file of
                    // the last line with the name plays.
                    if (line.File != null)
                    {
                        var kept = target.Lines.FindIndex(l => l.Hash == line.Hash);
                        target.Lines[kept] = target.Lines[kept] with { File = line.File };
                    }
                }
            }
        }
        foreach (var builder in builders.Values.OrderBy(b => b.Order))
        {
            var bankPath = InstallPaths.TryParse(VoiceBankFormat.BankPath(builder.Nickname));
            var voice = new Voice(builder.Nickname, builder.Section, builder.Extends, builder.Lines,
                bankPath, session.VoiceBank, builder.Origin, builder.ModId, builder.Face);
            result.Voices.Add(voice);
            result.ByHash.Add(builder.Hash, voice);
            result.BySection[builder.Section] = new SectionUse(voice, null);
            foreach (var line in voice.Lines)
                result.BySection[line.Section] = new SectionUse(voice, line);
        }
        return result;
    }

    /// <summary>The voice that gets the lines of a block, or null when the game drops them. A block with a new
    /// nickname makes a voice.</summary>
    private Builder? Target(Merged result, Dictionary<uint, Builder> builders, FileTable table, VoiceFile.Block block)
    {
        if (VoiceFile.DropOf(block, builders.ContainsKey) is { } drop)
        {
            // A voice-level drop names its [Voice]. The lines of a block outside a voice have no [Voice].
            if (block.Index >= 0)
                result.Drops.Add(new VoiceDrop(drop, table.Ref(block.Index), block.Name));
            else
                result.Drops.AddRange(block.Lines.Select(l => new VoiceDrop(drop, l.Section, l.Name)));
            return null;
        }
        if (block.Extend != null)
        {
            var known = builders[FLHash.CreateID(block.Name)];
            known.Extends.Add(table.Ref(block.Index));
            return known;
        }
        var (origin, modId, _, _) = session.EntryOrigin(table, block.Index, "nickname");
        var target = new Builder(block.Name, builders.Count, table.Ref(block.Index), origin, modId, block.Face);
        builders.Add(target.Hash, target);
        return target;
    }

    private sealed class Merged
    {
        public List<Voice> Voices { get; } = [];

        public Dictionary<uint, Voice> ByHash { get; } = [];

        /// <summary>The voice of each defining <c>[Voice]</c>, and the line of each <c>[Sound]</c> that the game
        /// keeps.</summary>
        public Dictionary<SectionRef, SectionUse> BySection { get; } = [];

        public List<VoiceDrop> Drops { get; } = [];
    }

    /// <summary>The voice of a section, and the line of a <c>[Sound]</c>, or null for the <c>[Voice]</c>.</summary>
    private sealed record SectionUse(Voice Voice, VoiceLine? Line);

    private sealed class Builder(string nickname, int order, SectionRef section, ValueOrigin origin, string? modId,
        VoiceFace face)
    {
        public string Nickname { get; } = nickname;

        /// <summary>The place of the voice in load order.</summary>
        public int Order { get; } = order;

        public uint Hash { get; } = FLHash.CreateID(nickname);

        public SectionRef Section { get; } = section;

        public ValueOrigin Origin { get; } = origin;

        public string? ModId { get; } = modId;

        public VoiceFace Face { get; } = face;

        public List<SectionRef> Extends { get; } = [];

        public List<VoiceLine> Lines { get; } = [];

        public HashSet<uint> Hashes { get; } = [];
    }
}

/// <summary>
/// The sections of one voices file in the blocks of the game: each <c>[Voice]</c> with the <c>[Sound]</c> sections
/// after it. The session keeps one for each W state of the file, so a new revision reads again only a changed file.
/// </summary>
internal sealed class VoiceFile
{
    private VoiceFile(FileTable table, IReadOnlyList<Block> blocks, string?[] ownerAt)
    {
        Table = table;
        Blocks = blocks;
        OwnerAt = ownerAt;
    }

    /// <summary>The sections that the file is for.</summary>
    public FileTable Table { get; }

    /// <summary>The blocks in file order. The first block has the index -1 when <c>[Sound]</c> sections come before
    /// the first <c>[Voice]</c>.</summary>
    public IReadOnlyList<Block> Blocks { get; }

    /// <summary>The voice name of the block of each section (see <see cref="VoiceIndex.VoiceOf"/>).</summary>
    public string?[] OwnerAt { get; }

    /// <summary>One <c>[Voice]</c> and its lines.</summary>
    /// <param name="Index">The index of the <c>[Voice]</c> in the table, or -1 for lines before the first
    /// <c>[Voice]</c>.</param>
    /// <param name="Nickname">The last <c>nickname</c> value, or null.</param>
    /// <param name="Extend">The last <c>extend</c> value, or null when it is empty. The game then reads the block as an
    /// extend.</param>
    /// <param name="Face">The face from the <c>script</c> lines.</param>
    /// <param name="Lines">The lines with a <c>msg</c> value, in file order.</param>
    public sealed record Block(int Index, string? Nickname, string? Extend, VoiceFace Face, IReadOnlyList<VoiceLine> Lines)
    {
        /// <summary>The voice name of the block: the extend, else the nickname, else an empty text.</summary>
        public string Name => Extend ?? Nickname ?? "";
    }

    /// <summary>Reads the blocks of a voices file, as the game reads the file.</summary>
    public static VoiceFile Read(FileTable table)
    {
        var ownerAt = new string?[table.Working.Count];
        return new VoiceFile(table, Parse(table.Working, table.Ref, ownerAt), ownerAt);
    }

    /// <summary>
    /// The blocks of the sections of a voices file outside the edit session, for example a file of the base folder. Such
    /// a file has no section identities, so each line names its section by its type and its place in the file.
    /// </summary>
    /// <param name="path">The install path of the file.</param>
    public static IReadOnlyList<Block> ReadBlocks(string path, IReadOnlyList<Section> sections) =>
        Parse(sections, i => new SectionRef(path, new SectionIdentity(sections[i].Name, null, Ordinal: i)),
            new string?[sections.Count]);

    /// <summary>
    /// What the game does with a block when it merges the voices files in load order. A block with a new nickname makes
    /// a voice, and a block with an extend adds its lines to an earlier voice. The game drops each other block.
    /// </summary>
    /// <param name="known">True when an earlier block made a voice with the FLHash.</param>
    /// <returns>Null when the block makes or extends a voice, else the drop.</returns>
    public static VoiceDropKind? DropOf(Block block, Func<uint, bool> known)
    {
        if (block.Index < 0 || block.Name.Length == 0)
            return VoiceDropKind.NoVoice;
        var isKnown = known(FLHash.CreateID(block.Name));
        if (block.Extend != null)
            return isKnown ? null : VoiceDropKind.UnknownExtend;
        return isKnown ? VoiceDropKind.RepeatedVoice : null;
    }

    private static List<Block> Parse(IReadOnlyList<Section> sections, Func<int, SectionRef> reference, string?[] ownerAt)
    {
        var blocks = new List<Block>();
        int index = -1;
        string? nickname = null, extend = null, owner = null;
        var face = VoiceFace.None;
        var lines = new List<VoiceLine>();
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (Is(section.Name, "Voice"))
            {
                if (index >= 0 || lines.Count > 0)
                    blocks.Add(new Block(index, nickname, extend, face, lines));
                index = i;
                nickname = Last(section, "nickname");
                // An empty extend line makes the block a voice with a nickname again, as in the game.
                extend = Last(section, "extend");
                face = FaceOf(section);
                owner = extend ?? nickname;
                lines = [];
                ownerAt[i] = owner;
            }
            else if (Is(section.Name, "Sound") || Is(section.Name, "VoiceSound"))
            {
                ownerAt[i] = owner;
                if (LineOf(section, reference(i)) is { } line)
                    lines.Add(line);
            }
        }
        if (index >= 0 || lines.Count > 0)
            blocks.Add(new Block(index, nickname, extend, face, lines));
        return blocks;
    }

    /// <summary>
    /// The line of a <c>[Sound]</c>, or null without a <c>msg</c> value. The last <c>msg</c> line gives the name. The
    /// game files a <c>file</c> value under the line name of that moment, so only a <c>file</c> line after the last
    /// <c>msg</c> line belongs to the line.
    /// </summary>
    private static VoiceLine? LineOf(Section section, SectionRef reference)
    {
        var lastMsg = -1;
        for (var i = 0; i < section.Count; i++)
        {
            if (Is(section[i].Name, "msg") && section[i].Count > 0)
                lastMsg = i;
        }
        if (lastMsg < 0 || Text(section[lastMsg][0]) is not { } name)
            return null;
        int? attenuation = null;
        string? file = null;
        for (var i = 0; i < section.Count; i++)
        {
            var entry = section[i];
            if (entry.Count == 0)
                continue;
            if (Is(entry.Name, "attenuation"))
                attenuation = entry[0].TryToInt32(out var value) ? value : null;
            else if (Is(entry.Name, "file") && i > lastMsg)
                file = Text(entry[0]);
        }
        return new VoiceLine(name, FLHash.CreateID(name), reference, attenuation, file);
    }

    /// <summary>The face of the <c>script</c> lines of a <c>[Voice]</c>.</summary>
    private static VoiceFace FaceOf(Section section)
    {
        var scripts = section.Where(e => Is(e.Name, "script") && e.Count > 0).Select(e => e[0].ToString().Trim()).ToList();
        if (scripts.Count == 0)
            return VoiceFace.None;
        var male = scripts.Any(s => s.StartsWith("SC_MLHEAD", StringComparison.OrdinalIgnoreCase));
        var female = scripts.Any(s => s.StartsWith("SC_FMHEAD", StringComparison.OrdinalIgnoreCase));
        return male == female ? VoiceFace.Other : male ? VoiceFace.Male : VoiceFace.Female;
    }

    /// <summary>Value 0 of the last line of a key, or null when that value is empty.</summary>
    private static string? Last(Section section, string key) =>
        section.LastOrDefault(e => Is(e.Name, key)) is { Count: > 0 } line ? Text(line[0]) : null;

    private static string? Text(ValueBase value) => value.ToString().Trim() is { Length: > 0 } text ? text : null;

    private static bool Is(string a, string b) => a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);
}
