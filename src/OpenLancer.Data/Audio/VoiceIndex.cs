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
internal sealed class VoiceIndex
{
    /// <summary>The voice of the player when <c>NewCharacter.ini</c> gives none, as in a new retail game.</summary>
    public const string PlayerFallbackVoice = "trent_voice";

    /// <summary>The speaker name of the player's ship.</summary>
    private const string PlayerSpeaker = "Player";

    /// <summary>The file of the new player, relative to the data folder. Its <c>[Pilot] voice</c> is the voice of the
    /// player.</summary>
    private const string NewCharacterFile = @"CHARACTERS\NewCharacter.ini";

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

    /// <summary>
    /// The voice name of the <c>[Voice]</c> before a section of a voices file: its <c>extend</c> value, else its
    /// nickname. Null for a section before the first <c>[Voice]</c>. The data list of the comm lines shows it.
    /// </summary>
    /// <param name="table">The sections of the voices file, as the lists read them.</param>
    /// <param name="index">The index of the section in the table.</param>
    internal string? VoiceOf(FileTable table, int index) => session.VoiceFile(table).OwnerAt[index];

    /// <summary>
    /// The voice of a mission speaker, as the game finds the speaker: <c>Player</c> talks with the <c>[Pilot] voice</c>
    /// of <c>NewCharacter.ini</c> in W, or with <see cref="PlayerFallbackVoice"/>. A mission ship talks with the
    /// <c>voice</c> of its <c>[NPC]</c>, and a formation with the voice of its first ship. A mission solar talks with its
    /// <c>voice</c>, and a system object with its <c>[Object] voice</c>. Null for a speaker without a voice, for example
    /// a loot or a name that the game does not find.
    /// </summary>
    /// <param name="script">The mission script of the speaker.</param>
    /// <param name="label">The speaker value of the mission line.</param>
    public string? SpeakerVoice(MissionDocument script, string label)
    {
        label = label.Trim();
        if (label.Equals(PlayerSpeaker, StringComparison.OrdinalIgnoreCase))
            return PlayerVoice();
        // The order and the letter case of the game: ships, formations and loot compare without letter case, mission
        // solars with letter case, and system objects by the FLHash of the name.
        if (Item(script, MissionSectionKind.Ship, label, StringComparison.OrdinalIgnoreCase) is { } ship)
            return ShipVoice(script, ship);
        if (Item(script, MissionSectionKind.Formation, label, StringComparison.OrdinalIgnoreCase) is { } formation)
        {
            return Value(formation.Section, "ship") is { } first &&
                   Item(script, MissionSectionKind.Ship, first, StringComparison.OrdinalIgnoreCase) is { } leader
                ? ShipVoice(script, leader)
                : null;
        }
        if (Item(script, MissionSectionKind.Loot, label, StringComparison.OrdinalIgnoreCase) != null)
            return null;
        if (Item(script, MissionSectionKind.Solar, label, StringComparison.Ordinal) is { } solar)
            return Value(solar.Section, "voice");
        return session.Nicknames.Find(label, zone: false) is { } systemObject &&
               session.OpenDocument(systemObject.Section.Path) is { } document &&
               document.IndexOf(systemObject.Section.Id) is >= 0 and var at
            ? Value(document.Working[at], "voice")
            : null;
    }

    /// <summary>
    /// The voice of one comm line of a mission script. <c>Act_SendComm</c> uses its voice value when the line has a
    /// head that resolves to a head of the body parts (not <c>NO_HEAD</c>), else the voice of the sender.
    /// <c>Act_EtherComm</c> uses its voice value. A <c>[Dialog]</c> row uses the voice of its speaker. Null for another
    /// line and for a line without a voice.
    /// </summary>
    /// <param name="script">The mission script of the line.</param>
    /// <param name="line">The line.</param>
    public string? LineVoice(MissionDocument script, MissionLine line)
    {
        if (!Sends(line))
            return null;
        if (line.Section.Kind == MissionSectionKind.Conversation)
            return line.Value(0) is { } speaker ? SpeakerVoice(script, speaker) : null;
        if (Is(line.Key, "Act_EtherComm"))
            return NonEmpty(line.Value(0));
        // The game reads the head only after a voice value, and it uses the voice only with a head of the body parts.
        if (NonEmpty(line.Value(4)) is { } voice && NonEmpty(line.Value(6)) is { } head &&
            !head.Equals("NO_HEAD", StringComparison.OrdinalIgnoreCase) && session.Lists.List("head")?.Find(head) != null)
            return voice;
        return line.Value(0) is { } sender ? SpeakerVoice(script, sender) : null;
    }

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
        if (Sends(line))
            return IsVoice(LineVoice(script, line), voice);
        if (CommLineOf(line) is not { } name)
            return false;
        var schema = MissionSchema.Retail;
        foreach (var section in script.Sections)
        {
            for (var i = 0; i < section.Section.Count; i++)
            {
                var other = MissionLine.Of(section, i, schema, schema.Section(section.Type));
                if (Sends(other) && CommLineOf(other) is { } sent && Is(sent, name) &&
                    IsVoice(LineVoice(script, other), voice))
                    return true;
            }
        }
        return false;
    }

    /// <summary>True for a mission line that sends a comm line: <c>Act_SendComm</c>, <c>Act_EtherComm</c> or a line of
    /// a <c>[Dialog]</c>.</summary>
    private static bool Sends(MissionLine line) => line.Section.Kind == MissionSectionKind.Conversation
        ? Is(line.Key, "line")
        : Is(line.Key, "Act_SendComm") || Is(line.Key, "Act_EtherComm");

    /// <summary>The comm line that a mission line names, or null.</summary>
    private static string? CommLineOf(MissionLine line) =>
        line.Specs.FirstOrDefault(s => s.Kind == MissionValueKind.CommLine) is { } spec ? line.Value(spec.Index) : null;

    /// <summary>True when a voice value names the voice. The game finds a voice by the FLHash of its name, so the
    /// letter case does not count.</summary>
    private static bool IsVoice(string? value, string voice) =>
        value != null && FLHash.CreateID(value.Trim()) == FLHash.CreateID(voice.Trim());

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

    /// <summary>The voice of the player: the first <c>[Pilot] voice</c> of <c>NewCharacter.ini</c> in W.</summary>
    private string PlayerVoice()
    {
        var sections = session.DataPath(NewCharacterFile) is { } path ? session.WorkingSections(path) : null;
        return sections?.Where(s => Is(s.Name, "Pilot")).Select(s => Value(s, "voice")).FirstOrDefault(v => v != null)
               ?? PlayerFallbackVoice;
    }

    /// <summary>The voice of the <c>[NPC]</c> that the <c>npc</c> line of a mission ship names.</summary>
    private static string? ShipVoice(MissionDocument script, MissionSection ship) =>
        Value(ship.Section, "npc") is { } npc &&
        Item(script, MissionSectionKind.Npc, npc, StringComparison.OrdinalIgnoreCase) is { } section
            ? Value(section.Section, "voice")
            : null;

    /// <summary>The first section of a kind with a nickname.</summary>
    private static MissionSection? Item(MissionDocument script, MissionSectionKind kind, string nickname,
        StringComparison comparison) =>
        script.OfKind(kind).FirstOrDefault(s => s.Nickname?.Trim().Equals(nickname, comparison) == true);

    /// <summary>Value 0 of the first line of a key, or null without a value.</summary>
    private static string? Value(Section section, string key) =>
        section.FirstOrDefault(e => Is(e.Name, key) && e.Count > 0) is { } line ? NonEmpty(line[0].ToString()) : null;

    private static string? NonEmpty(string? text) => text?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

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
                        target.Lines.Add(line);
                    else
                        result.Drops.Add(new VoiceDrop(VoiceDropKind.RepeatedLine, line.Section, line.Name));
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
        }
        return result;
    }

    /// <summary>The voice that gets the lines of a block, or null when the game drops them. A block with a new
    /// nickname makes a voice.</summary>
    private Builder? Target(Merged result, Dictionary<uint, Builder> builders, FileTable table, VoiceFile.Block block)
    {
        var drop = (VoiceDropKind?)null;
        var name = block.Extend ?? block.Nickname ?? "";
        Builder? target = null;
        if (block.Index < 0 || name.Length == 0)
            drop = VoiceDropKind.NoVoice;
        else if (block.Extend is { } extend)
        {
            target = builders.GetValueOrDefault(FLHash.CreateID(extend));
            if (target == null)
                drop = VoiceDropKind.UnknownExtend;
            else
                target.Extends.Add(table.Ref(block.Index));
        }
        else if (builders.ContainsKey(FLHash.CreateID(name)))
            drop = VoiceDropKind.RepeatedVoice;
        else
        {
            var (origin, modId, _, _) = session.EntryOrigin(table, block.Index, "nickname");
            target = new Builder(name, builders.Count, table.Ref(block.Index), origin, modId, block.Face);
            builders.Add(target.Hash, target);
        }
        if (drop is not { } kind)
            return target;
        // A voice-level drop names its [Voice]. The lines of a block outside a voice have no [Voice].
        if (block.Index >= 0)
            result.Drops.Add(new VoiceDrop(kind, table.Ref(block.Index), name));
        else
            result.Drops.AddRange(block.Lines.Select(l => new VoiceDrop(kind, l.Section, l.Name)));
        return null;
    }

    private sealed class Merged
    {
        public List<Voice> Voices { get; } = [];

        public Dictionary<uint, Voice> ByHash { get; } = [];

        public List<VoiceDrop> Drops { get; } = [];
    }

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
    public sealed record Block(int Index, string? Nickname, string? Extend, VoiceFace Face, IReadOnlyList<VoiceLine> Lines);

    /// <summary>Reads the blocks of a voices file, as the game reads the file.</summary>
    public static VoiceFile Read(FileTable table)
    {
        var blocks = new List<Block>();
        var ownerAt = new string?[table.Working.Count];
        int index = -1;
        string? nickname = null, extend = null, owner = null;
        var face = VoiceFace.None;
        var lines = new List<VoiceLine>();
        for (var i = 0; i < table.Working.Count; i++)
        {
            var section = table.Working[i];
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
                if (LineOf(section, table.Ref(i)) is { } line)
                    lines.Add(line);
            }
        }
        if (index >= 0 || lines.Count > 0)
            blocks.Add(new Block(index, nickname, extend, face, lines));
        return new VoiceFile(table, blocks, ownerAt);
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
