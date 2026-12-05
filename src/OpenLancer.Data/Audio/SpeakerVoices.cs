using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Missions;

namespace OpenLancer.Data.Audio;

/// <summary>The data outside a mission script that tells the voice of a mission speaker. The voice index of the edit
/// session reads it from W, and <see cref="VoiceFacts"/> holds a copy for the worker of the mission checks.</summary>
internal interface ISpeakerFacts
{
    /// <summary>The voice of the player: the first <c>[Pilot] voice</c> of <c>NewCharacter.ini</c>, or
    /// <see cref="VoiceIndex.PlayerFallbackVoice"/>.</summary>
    string PlayerVoice { get; }

    /// <summary>True when a system has an object with the name, without letter case. The voice is the
    /// <c>[Object] voice</c> of the first such object, or null.</summary>
    bool TryObjectVoice(string name, out string? voice);

    /// <summary>True when the body parts have a head with the name.</summary>
    bool IsHead(string name);
}

/// <summary>The voice of a mission speaker.</summary>
/// <param name="Found">True when the game finds the speaker: the player, an item of the script or an object of a
/// system.</param>
/// <param name="Voice">The voice of the speaker, or null for a speaker without a voice.</param>
internal readonly record struct VoiceOfSpeaker(bool Found, string? Voice);

/// <summary>
/// The rules of the game for the voice of a mission speaker and of a comm line of a mission script. The edit session
/// and the worker of the mission checks use the same rules (see <see cref="ISpeakerFacts"/>).
/// </summary>
internal static class SpeakerVoices
{
    /// <summary>The speaker name of the player's ship.</summary>
    public const string Player = "Player";

    /// <summary>The head value that gives a line no head.</summary>
    public const string NoHead = "NO_HEAD";

    /// <summary>
    /// The voice of a mission speaker, as the game finds the speaker: <c>Player</c> talks with the voice of the player.
    /// A mission ship talks with the <c>voice</c> of its <c>[NPC]</c>, and a formation with the voice of its first ship.
    /// A loot has no voice. A mission solar talks with its <c>voice</c>, and a system object with its
    /// <c>[Object] voice</c>.
    /// </summary>
    /// <param name="facts">The data outside the script.</param>
    /// <param name="script">The mission script of the speaker.</param>
    /// <param name="label">The speaker value of the mission line.</param>
    public static VoiceOfSpeaker Of(ISpeakerFacts facts, MissionDocument script, string label)
    {
        label = label.Trim();
        if (IsPlayer(label))
            return new VoiceOfSpeaker(true, facts.PlayerVoice);
        // The order and the letter case of the game: ships and formations compare without letter case, loot and
        // mission solars with letter case, and system objects without letter case.
        if (Item(script, MissionSectionKind.Ship, label, StringComparison.OrdinalIgnoreCase) is { } ship)
            return new VoiceOfSpeaker(true, ShipVoice(script, ship));
        if (Item(script, MissionSectionKind.Formation, label, StringComparison.OrdinalIgnoreCase) is { } formation)
        {
            return new VoiceOfSpeaker(true, Value(formation.Section, "ship") is { } first &&
                                            Item(script, MissionSectionKind.Ship, first, StringComparison.OrdinalIgnoreCase)
                                                is { } leader
                ? ShipVoice(script, leader)
                : null);
        }
        if (Item(script, MissionSectionKind.Loot, label, StringComparison.Ordinal) != null)
            return new VoiceOfSpeaker(true, null);
        if (Item(script, MissionSectionKind.Solar, label, StringComparison.Ordinal) is { } solar)
            return new VoiceOfSpeaker(true, Value(solar.Section, "voice"));
        return facts.TryObjectVoice(label, out var voice) ? new VoiceOfSpeaker(true, voice) : default;
    }

    /// <summary>
    /// The voice of one comm line of a mission script: the voice value of the line (see <see cref="OwnVoice"/>), else
    /// the voice of its speaker (see <see cref="SpeakerOf"/>). Null for another line and for a line without a voice.
    /// </summary>
    public static string? LineVoice(ISpeakerFacts facts, MissionDocument script, MissionLine line)
    {
        if (!Sends(line))
            return null;
        if (OwnVoice(facts, line) is { } voice)
            return voice;
        return SpeakerOf(line) is { } speaker ? Of(facts, script, speaker).Voice : null;
    }

    /// <summary>
    /// The voice value that a comm line uses itself, or null. <c>Act_EtherComm</c> uses its voice value.
    /// <c>Act_SendComm</c> uses its voice value only with a head of the body parts (not <see cref="NoHead"/>). A
    /// <c>[Dialog]</c> row has no voice value.
    /// </summary>
    public static string? OwnVoice(ISpeakerFacts facts, MissionLine line)
    {
        if (line.Section.Kind == MissionSectionKind.Conversation)
            return null;
        if (Is(line.Key, "Act_EtherComm"))
            return NonEmpty(line.Value(0));
        // The game reads the head only after a voice value, and it uses the voice only with a head of the body parts.
        return Is(line.Key, "Act_SendComm") && NonEmpty(line.Value(4)) is { } voice &&
               NonEmpty(line.Value(6)) is { } head && !Is(head, NoHead) && facts.IsHead(head)
            ? voice
            : null;
    }

    /// <summary>The speaker of a comm line whose voice is the voice of its speaker: the sender of
    /// <c>Act_SendComm</c>, or the speaker of a <c>[Dialog]</c> row. Null for <c>Act_EtherComm</c> and for another
    /// line.</summary>
    public static string? SpeakerOf(MissionLine line) =>
        Sends(line) && !Is(line.Key, "Act_EtherComm") ? NonEmpty(line.Value(0)) : null;

    /// <summary>True for a mission line that sends a comm line: <c>Act_SendComm</c>, <c>Act_EtherComm</c> or a line of
    /// a <c>[Dialog]</c>.</summary>
    public static bool Sends(MissionLine line) => line.Section.Kind == MissionSectionKind.Conversation
        ? Is(line.Key, "line")
        : Is(line.Key, "Act_SendComm") || Is(line.Key, "Act_EtherComm");

    /// <summary>The comm line that a mission line names, or null.</summary>
    public static string? CommLineOf(MissionLine line) =>
        line.Specs.FirstOrDefault(s => s.Kind == MissionValueKind.CommLine) is { } spec ? NonEmpty(line.Value(spec.Index)) : null;

    /// <summary>What the game does with a comm line that is not in the voice that plays it (rule V09 of the save
    /// checks). The mission studio and the comm line picker give the same text.</summary>
    /// <param name="who">The speaker of the line, or a name of the line without a speaker.</param>
    public static string NotInVoiceText(string who, string voice, string line) =>
        $"{who} talks with the voice {voice}, and that voice has no comm line {line}. The game plays nothing and ends " +
        "this line only when another comm line plays at that time.";

    /// <summary>True for the speaker name of the player, without letter case.</summary>
    public static bool IsPlayer(string label) => Is(label, Player);

    /// <summary>True when a voice value names the voice. The game finds a voice by the FLHash of its name, so the
    /// letter case does not count.</summary>
    public static bool IsVoice(string? value, string voice) =>
        value != null && FLHash.CreateID(value.Trim()) == FLHash.CreateID(voice.Trim());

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

    /// <summary>The <c>[Object] voice</c> of an object of a system: value 0 of its first <c>voice</c> line, or null
    /// without a value.</summary>
    internal static string? ObjectVoice(SectionView view) =>
        view.Lines("voice").FirstOrDefault(l => l.Values.Count > 0) is { } line ? NonEmpty(line.Values[0].ToString()) : null;

    /// <summary>Value 0 of the first line of a key, or null without a value.</summary>
    internal static string? Value(Section section, string key) =>
        section.FirstOrDefault(e => Is(e.Name, key) && e.Count > 0) is { } line ? NonEmpty(line[0].ToString()) : null;

    /// <summary>The text without spaces at the ends, or null for an empty text.</summary>
    internal static string? NonEmpty(string? text) => text?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    private static bool Is(string a, string b) => a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A copy of the voice data of W for the worker of the mission checks: the voice of the player, the voice of each
/// object of the systems, the heads, and the comm lines of each voice after the rules of the game. The worker cannot
/// read the edit session, so it reads this copy (see <see cref="MissionWorld"/>).
/// </summary>
internal sealed class VoiceFacts : ISpeakerFacts
{
    private readonly IReadOnlyDictionary<string, string?> objects;
    private readonly IReadOnlySet<string> heads;
    private readonly IReadOnlyDictionary<uint, IReadOnlySet<uint>> lines;

    /// <param name="playerVoice">The voice of the player.</param>
    /// <param name="objects">The voice of each object of the systems, or null, by its nickname without letter
    /// case.</param>
    /// <param name="heads">The heads of the body parts, without letter case.</param>
    /// <param name="lines">The FLHash of each comm line of each voice, by the FLHash of the voice.</param>
    public VoiceFacts(string playerVoice, IReadOnlyDictionary<string, string?> objects, IReadOnlySet<string> heads,
        IReadOnlyDictionary<uint, IReadOnlySet<uint>> lines)
    {
        PlayerVoice = playerVoice;
        this.objects = objects;
        this.heads = heads;
        this.lines = lines;
    }

    public string PlayerVoice { get; }

    /// <summary>The mods that change the voice data of the base game, or null for the voice data of W. Only the voice
    /// data of the base game for the base-game runs has it (see <see cref="WithBase"/>).</summary>
    public VoiceChanges? Changes { get; private init; }

    /// <summary>The voice of each object of the systems, or null, by its nickname without letter case.</summary>
    internal IReadOnlyDictionary<string, string?> Objects => objects;

    /// <summary>The FLHash of each comm line of each voice, by the FLHash of the voice.</summary>
    internal IReadOnlyDictionary<uint, IReadOnlySet<uint>> Lines => lines;

    /// <summary>The voice data of the base game for the base-game runs of the mission checks (decision D551). It keeps
    /// the heads of this voice data.</summary>
    /// <param name="changes">The mods that change the parts that differ from this voice data.</param>
    internal VoiceFacts WithBase(string playerVoice, IReadOnlyDictionary<string, string?> baseObjects,
        IReadOnlyDictionary<uint, IReadOnlySet<uint>> baseLines, VoiceChanges changes) =>
        new(playerVoice, baseObjects, heads, baseLines) { Changes = changes };

    /// <summary>The comm lines of each voice of the voices files in load order, with the merge rule of the game (see
    /// <see cref="VoiceFile.DropOf"/>).</summary>
    /// <param name="files">The blocks of each voices file in load order.</param>
    internal static IReadOnlyDictionary<uint, IReadOnlySet<uint>> MergeLines(IEnumerable<IReadOnlyList<VoiceFile.Block>> files)
    {
        var result = new Dictionary<uint, HashSet<uint>>();
        foreach (var block in files.SelectMany(f => f))
        {
            if (VoiceFile.DropOf(block, result.ContainsKey) != null)
                continue;
            var hash = FLHash.CreateID(block.Name);
            if (!result.TryGetValue(hash, out var target))
                result[hash] = target = [];
            target.UnionWith(block.Lines.Select(l => l.Hash));
        }
        return result.ToDictionary(p => p.Key, p => (IReadOnlySet<uint>)p.Value);
    }

    public bool TryObjectVoice(string name, out string? voice) => objects.TryGetValue(name.Trim(), out voice);

    public bool IsHead(string name) => heads.Contains(name.Trim());

    /// <summary>True when a voice of W has the name, as the game finds a voice by its FLHash.</summary>
    public bool Knows(string voice) => lines.ContainsKey(FLHash.CreateID(voice.Trim()));

    /// <summary>True when a voice has a comm line, by the FLHash of the line name as the game finds it.</summary>
    public bool HasLine(string voice, string line) =>
        lines.TryGetValue(FLHash.CreateID(voice.Trim()), out var hashes) && hashes.Contains(FLHash.CreateID(line.Trim()));
}

/// <summary>
/// The mods that change the voice data of the base game (decision D551): the voice of the player, the voice of an
/// object of a system, and the comm lines of a voice. It holds only the parts whose value differs from the base game.
/// Each part has the last mod that changes its file.
/// </summary>
/// <param name="Player">The mod that changes the voice of the player, or null.</param>
/// <param name="Objects">The mod that changes the voice of each object, by its nickname without letter case.</param>
/// <param name="Voices">The mod that changes the comm lines of each voice, by the FLHash of the voice.</param>
internal sealed record VoiceChanges(string? Player, IReadOnlyDictionary<string, string> Objects,
    IReadOnlyDictionary<uint, string> Voices)
{
    /// <summary>True when the mod changes a part.</summary>
    public bool Names(string mod) =>
        string.Equals(Player, mod, StringComparison.OrdinalIgnoreCase) ||
        Objects.Values.Concat(Voices.Values).Contains(mod, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The mod that changes the voice data that a comm line of a mission script reads, or null. The voice of the speaker
    /// counts first: the voice of the player or of an object of a system. Then the comm lines of the voice that plays
    /// the line count.
    /// </summary>
    /// <param name="current">The voice data of W.</param>
    public string? ModOf(ISpeakerFacts current, MissionDocument script, MissionLine line)
    {
        if (SpeakerVoices.OwnVoice(current, line) == null && SpeakerVoices.SpeakerOf(line) is { } speaker &&
            (SpeakerVoices.IsPlayer(speaker) ? Player : Objects.GetValueOrDefault(speaker.Trim())) is { } mod)
            return mod;
        return SpeakerVoices.LineVoice(current, script, line) is { } voice
            ? Voices.GetValueOrDefault(FLHash.CreateID(voice.Trim()))
            : null;
    }
}
