using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Audio;

/// <summary>The kind of an item of the voice plans.</summary>
internal enum VoiceItemKind
{
    /// <summary>A <c>[Voice]</c> of a voices file.</summary>
    Voice,

    /// <summary>A comm line: a <c>[Sound]</c> of a voice.</summary>
    Line,

    /// <summary>A <c>[Sound]</c> of a sounds file.</summary>
    Sound,
}

/// <summary>A voice, a comm line or a sound of W, by its name: the target of a rename of the voice plans.</summary>
/// <param name="Name">The nickname of the voice or of the sound, or the name of the line.</param>
/// <param name="Voice">The nickname of the voice of a line, else null.</param>
internal sealed record VoiceItem(VoiceItemKind Kind, string Name, string? Voice = null)
{
    public static VoiceItem OfVoice(string nickname) => new(VoiceItemKind.Voice, nickname);

    public static VoiceItem OfLine(string voice, string line) => new(VoiceItemKind.Line, line, voice);

    public static VoiceItem OfSound(string nickname) => new(VoiceItemKind.Sound, nickname);
}

internal static partial class VoicePlans
{
    private const string ExtendKey = "extend";
    private const string FileKey = "file";
    private const string NicknameKey = "nickname";
    private const string MsgKey = "msg";

    /// <summary>
    /// The voice, the comm line or the sound of a section of W, or null for another section. These are the
    /// <c>[Voice]</c> that defines a voice, a <c>[Sound]</c> that the game keeps as a comm line of a voice, and a
    /// <c>[Sound]</c> of a sounds file that the list of sounds keeps. A <c>[Voice]</c> with <c>extend</c> and a section
    /// that the game drops are not items of the plans.
    /// </summary>
    public static VoiceItem? ItemAt(EditSession session, SectionRef section)
    {
        if (session.Voices.DefinedAt(section) is { } voice)
            return VoiceItem.OfVoice(voice.Nickname);
        if (session.Voices.LineAt(section) is ({ } owner, { } line))
            return VoiceItem.OfLine(owner.Nickname, line.Name);
        return section.Id.Type.Equals(SoundType, StringComparison.OrdinalIgnoreCase) &&
               session.IsSoundsFile(section.Path) && section.Id.Key is { } key &&
               session.Lists.List(SoundList)?.Find(key) is { Section: { } kept } sound && kept.Equals(section)
            ? VoiceItem.OfSound(sound.Value)
            : null;
    }

    /// <summary>
    /// True for a key of an item of the active mod that only a rename changes: the <c>nickname</c> of its
    /// <c>[Voice]</c>, the <c>msg</c> of its comm line, the <c>nickname</c> of its sound, and the <c>file</c> of its
    /// sound when that line names the WAV file of its name. A rename moves the bank, the leaf or the WAV file with the
    /// name. A change of the key alone would disconnect the item from its audio.
    /// </summary>
    /// <remarks>A rename refuses an item of the base game or of a lower mod, and moves no audio of it. So its keys stay
    /// open to a patch, except the key line that finds the section. The <c>file</c> of a comm line names a loose WAV
    /// file, which the game reads only when the voice has no bank. A rename does not change it. A rename also does not
    /// change a <c>file</c> line of a sound that names another WAV file. So a field edit can change these lines.</remarks>
    public static bool IsNameKey(EditSession session, SectionRef section, string name)
    {
        static bool Is(string name, string key) => name.Equals(key, StringComparison.OrdinalIgnoreCase);

        if (session.ActiveMod is not { } active)
            return false;
        if (session.Voices.DefinedAt(section) is { } voice)
            return voice.Origin == ValueOrigin.ActiveMod && Is(name, NicknameKey);
        if (session.Voices.LineAt(section) is ({ } owner, _))
            return owner.Origin == ValueOrigin.ActiveMod && Is(name, MsgKey);
        if (ItemAt(session, section) is not { Kind: VoiceItemKind.Sound } item ||
            session.Lists.List(SoundList)?.Find(item.Name) is not { Origin: ValueOrigin.ActiveMod })
        {
            return false;
        }
        return Is(name, NicknameKey) || (Is(name, FileKey) && SoundWav(session, active, section, item.Name) != null);
    }

    /// <summary>
    /// Plans a new name for a voice, a comm line or a sound of the active mod, as one entry of the edit history: "Rename
    /// &lt;old&gt; to &lt;new&gt;". Each line that names the item follows the rename in the same entry.
    /// </summary>
    /// <remarks>
    /// <para>A voice: the <c>nickname</c> line, each <c>extend</c> of the files of the mod, the bank (it moves to the
    /// path of the new name), the voice values of the mission scripts, the lines of the data lists that name the voice
    /// (for example <c>[Object] voice</c>) and the entries of <c>audio\lines.json</c>.</para>
    /// <para>A comm line: the <c>msg</c> line, the leaf of the bank (the new hash, the same audio), the mission lines
    /// that name the line of this voice (see <see cref="MissionReferences.OfVoice"/>) and the entry. A line of another
    /// voice with the same name keeps its name.</para>
    /// <para>A sound: the <c>nickname</c>, the WAV file and the <c>file</c> line when the file has the path of the old
    /// name, the template of each SOUND entity of the cutscenes, the sound values of the mission scripts, the lines of the
    /// data lists that name the sound and the entry.</para>
    /// <para>A rename that changes other files, or that leaves a line with the old name, needs a confirmation. A voice,
    /// a line or a sound of the base game or of a lower mod keeps its name.</para>
    /// </remarks>
    /// <param name="banks">The codec that reads and writes the bank of a line.</param>
    /// <param name="item">The voice, the line or the sound.</param>
    /// <param name="newName">The new name. It follows the rule of a new item of its kind.</param>
    public static VoicePlan Rename(EditSession session, IVoiceBankCodec banks, VoiceItem item, string newName) =>
        item.Kind switch
        {
            VoiceItemKind.Voice => RenameVoice(session, item.Name.Trim(), newName.Trim()),
            VoiceItemKind.Line => RenameLine(session, banks, item.Voice?.Trim() ?? "", item.Name.Trim(), newName.Trim()),
            _ => RenameSound(session, item.Name.Trim(), newName.Trim()),
        };

    private static VoicePlan RenameVoice(EditSession session, string nickname, string name)
    {
        var plan = new VoicePlan($"Rename {nickname} to {name}");
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (OwnVoice(session, plan, active, nickname, "rename") is not { } found)
            return plan;
        var old = found.Nickname;
        if (RefuseSameName(plan, found.Section, old, name))
            return plan;
        if (VoiceNameProblem(name) is { } nameProblem)
            return plan.Refuse(found.Section.Path, nameProblem, found.Section, MissionErrors.NameInvalid);
        if (session.Voices.Find(name) is { } taken)
        {
            return plan.Refuse(found.Section.Path, $"The voice {taken.Nickname} exists in " +
                                                   $"{taken.Section.Path}. The game keeps only " +
                                                   "the first voice of a name, so use a new name.", taken.Section,
                VoiceTaken);
        }
        var newBank = VoiceBankFormat.BankPath(name);
        if (ContentPaths.Taken(session, newBank))
        {
            return plan.Refuse(newBank, $"The game or a mod has the file {newBank}. The bank of the voice moves to this " +
                                        "path, so use a name with no such file.", found.Section, BankTaken);
        }

        var warnings = new List<Diagnostic>();
        var changes = new List<SectionRef>();
        var commands = new List<EditCommand>();
        RenameReferences(session, VoiceList, old, name, warnings, changes, commands);
        foreach (var extend in Extends(session, active, found))
        {
            if (session.Get(extend)?.ReadOnlyReason is { } reason)
            {
                warnings.Add(KeptLine(extend, ExtendKey, reason, closed: false));
                continue;
            }
            commands.Add(EditCommand.SetLinesFromText(extend, ExtendKey, [name]));
            changes.Add(extend);
        }
        var renamed = found.Section with { Id = found.Section.Id with { Key = name } };
        commands.Add(EditCommand.Rename(found.Section, name));
        changes.Insert(0, renamed);

        var oldBank = VoiceBankFormat.BankPath(old);
        if (session.LowerLayerHas(oldBank))
        {
            warnings.Add(Diagnostic.Warning(oldBank, $"The game or a mod has the file {oldBank}. The rename does not move " +
                                                     $"it, so the voice {name} has no bank and plays no line until it " +
                                                     "gets new lines.") with { Target = renamed });
        }
        else
        {
            if (!ReadAsset(session, plan, oldBank, found.Section, BankUnreadable, out var bank))
                return plan;
            if (bank != null && !MoveAsset(plan, active, oldBank, newBank, bank, commands))
                return plan;
        }

        var missionSections = new List<SectionRef>();
        if (session.Missions.References.Rename(MissionReferences.VoiceKinds, old, name, warnings, missionSections) is
            { } mission)
            commands.Add(mission);
        changes.AddRange(missionSections);
        if (!ChangeEntries(session, plan, lines => lines.RenameVoice(old, name), commands))
            return plan;

        plan.Voice = name;
        return Renamed(session, plan, old, name, renamed, commands, changes, warnings, [], session.Snapshot());
    }

    private static VoicePlan RenameLine(EditSession session, IVoiceBankCodec banks, string voice, string line, string name)
    {
        var plan = new VoicePlan($"Rename {line} to {name}");
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (FindLine(session, plan, voice, line) is not ({ } found, { } kept) ||
            RefuseLowerLine(plan, found, kept, "keeps its name"))
            return plan;
        if (OwnFileProblem(session, active, found) is { } fileProblem)
            return plan.Refuse(found.Section.Path, fileProblem, found.Section, NotOwnFile);
        var old = kept.Name;
        if (RefuseSameName(plan, kept.Section, old, name))
            return plan;
        if (LineNameProblem(name) is { } nameProblem)
            return plan.Refuse(found.Section.Path, nameProblem, kept.Section, MissionErrors.NameInvalid);
        if (RefuseTakenLine(plan, found, name))
            return plan;

        var commands = new List<EditCommand> { EditCommand.SetLinesFromText(kept.Section, MsgKey, [name]) };
        if (ReadBank(session, banks, plan, found, out var bank) is not { } leaves)
            return plan;
        var at = leaves.FindIndex(l => VoiceBankFormat.LeafHash(l.Name) == kept.Hash);
        List<string> changedFiles = [];
        if (at >= 0)
        {
            // The new name gets the audio of the old leaf. A leaf without a line that has the new hash goes, so the bank
            // keeps one leaf for each hash.
            var hash = FLHash.CreateID(name);
            var moved = leaves[at] with { Name = VoiceBankFormat.LeafName(name) };
            leaves = leaves.Where(l => VoiceBankFormat.LeafHash(l.Name) != hash).ToList();
            leaves[leaves.FindIndex(l => VoiceBankFormat.LeafHash(l.Name) == kept.Hash)] = moved;
            if (WriteBank(banks, plan, active, found, bank, leaves, [], changedFiles) is not { } write)
                return plan;
            commands.Add(write);
        }

        var warnings = new List<Diagnostic>();
        var missionSections = new List<SectionRef>();
        var references = session.Missions.References;
        if (references.Rename(MissionReferences.CommLineKinds, old, name, warnings, missionSections,
                references.OfVoice(found.Nickname)) is { } mission)
            commands.Add(mission);
        if (!ChangeEntries(session, plan, lines => lines.RenameLine(found.Nickname, old, name), commands))
            return plan;

        plan.Voice = found.Nickname;
        plan.Line = name;
        plan.ChangedFiles = changedFiles;
        // A line name is a name in one voice, so a text that names it can name a line of another voice. The rename gives
        // no mentions.
        return Renamed(session, plan, old, name, kept.Section, commands, [kept.Section, .. missionSections], warnings, [],
            session.Snapshot(), mentions: false);
    }

    private static VoicePlan RenameSound(EditSession session, string nickname, string name)
    {
        var plan = new VoicePlan($"Rename {nickname} to {name}");
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (OwnSound(session, plan, active, nickname, "keeps its name", "renames") is not ({ } old, { } section))
            return plan;
        var own = ContentPaths.SoundsFile(active.Id);
        if (RefuseSameName(plan, section, old, name))
            return plan;
        if (SoundNameProblem(name) is { } nameProblem)
            return plan.Refuse(own, nameProblem, section, MissionErrors.NameInvalid);
        if (session.Lists.List(SoundList)?.Find(name) is { } taken)
        {
            var where = taken.Section is { } other ? $" in {other.Path}" : "";
            return plan.Refuse(own, $"The sound {taken.Value} exists{where}. A cutscene finds a sound by its name, so use " +
                                    "a new name.", taken.Section, SoundTaken);
        }

        var warnings = new List<Diagnostic>();
        var changes = new List<SectionRef>();
        var commands = new List<EditCommand>();
        RenameReferences(session, SoundList, old, name, warnings, changes, commands);
        // The WAV file of the old name moves when the file line names it. A file line that names another file stays.
        var newWav = ContentPaths.SoundAudioFile(active.Id, name);
        if (SoundWav(session, active, section, old) is { } oldWav)
        {
            if (!ReadAsset(session, plan, oldWav, section, null, out var wav))
                return plan;
            if (wav != null)
            {
                if (ContentPaths.Taken(session, newWav))
                {
                    return plan.Refuse(newWav, $"The game or a mod has the file {newWav}. The WAV file of the sound moves " +
                                               "to this path, so use a name with no such file.", section, SoundTaken);
                }
                commands.Add(EditCommand.SetLinesFromText(section, FileKey, [ContentPaths.DataValue(newWav)!]));
                if (!MoveAsset(plan, active, oldWav, newWav, wav, commands))
                    return plan;
            }
        }
        var renamed = section with { Id = section.Id with { Key = name } };
        commands.Add(EditCommand.Rename(section, name));
        changes.Insert(0, renamed);

        var cutscenes = ItemEdits.FollowedTemplates(session, new HashSet<ThnItemKind> { ThnItemKind.Sound }, old, warnings);
        commands.AddRange(cutscenes.Select(c => ItemEdits.SetTemplate(c, name)));
        var missionSections = new List<SectionRef>();
        if (session.Missions.References.Rename(MissionReferences.SoundKinds, old, name, warnings, missionSections) is
            { } mission)
            commands.Add(mission);
        changes.AddRange(missionSections);
        if (!ChangeEntries(session, plan, lines => lines.RenameSound(old, name), commands))
            return plan;

        plan.Sound = name;
        var snapshot = session.Snapshot();
        return Renamed(session, plan, old, name, renamed, commands, changes, warnings, cutscenes,
            () => snapshot() && ItemEdits.NameTemplates(session, cutscenes, old));
    }

    /// <summary>The list of the voices of W.</summary>
    private const string VoiceList = "voice";

    /// <summary>
    /// Gives the plan of a rename its command and its results. The plan needs a confirmation when the rename changes a
    /// file other than the file of the item, a cutscene, or when it gives a warning or a mention.
    /// </summary>
    /// <param name="item">The section of the item after the rename.</param>
    /// <param name="changes">The sections that the rename changes, with their identities after the rename. The first one
    /// is the item.</param>
    /// <param name="unchanged">True while W is as the plan read it.</param>
    /// <param name="mentions">True to give the files that name the old name as text and that the rename does not
    /// change.</param>
    private static VoicePlan Renamed(EditSession session, VoicePlan plan, string old, string name, SectionRef item,
        List<EditCommand> commands, List<SectionRef> changes, List<Diagnostic> warnings, List<ThnRef> cutscenes,
        Func<bool> unchanged, bool mentions = true)
    {
        plan.Label = $"Rename {old} to {name}";
        plan.Changes = changes.Distinct().ToList();
        plan.Warnings = warnings;
        plan.CutsceneChanges = cutscenes;
        if (mentions)
        {
            var changed = changes.Select(c => c.Path).Concat(cutscenes.Select(c => c.Path))
                .Select(p => VfsPath.Normalize(p) ?? p).ToHashSet(VfsPath.Comparer);
            plan.Mentions = session.StoryMentions(old).Where(m => !changed.Contains(VfsPath.Normalize(m.Path) ?? m.Path))
                .Select(m => new NamedMention(old, m.Path, m.Count)).ToList();
        }
        plan.NeedsConfirmation = warnings.Count > 0 || plan.Mentions.Count > 0 || cutscenes.Count > 0 ||
                                 changes.Any(c => !VfsPath.Comparer.Equals(c.Path, item.Path));
        plan.SelectAfter = item;
        plan.Command = EditCommand.Group(plan.Label, commands, unchanged);
        return plan;
    }

    /// <summary>True after a refusal of the plan for a new name that is the old name, also in another letter case. The
    /// game finds voices, lines and sounds without letter case.</summary>
    private static bool RefuseSameName(VoicePlan plan, SectionRef item, string old, string name)
    {
        if (!old.Equals(name, StringComparison.OrdinalIgnoreCase))
            return false;
        plan.Refuse(item.Path, $"The new name {name} must differ from {old} in more than letter case. The game finds the " +
                               "name without letter case.", item, MissionErrors.NameInvalid);
        return true;
    }

    /// <summary>
    /// Adds the commands that give the lines of the data lists that name an item the new name, for example the
    /// <c>[Object] voice</c> of a system file. A line that the editor cannot change keeps the old name, and a warning
    /// tells it.
    /// </summary>
    /// <param name="changes">Gets each section that a command changes, once.</param>
    private static void RenameReferences(EditSession session, string list, string old, string name,
        List<Diagnostic> warnings, List<SectionRef> changes, List<EditCommand> commands)
    {
        foreach (var reference in session.Lists.ReferencesTo(list, old))
        {
            if (session.Get(reference.Section)?.ReadOnlyReason is { } reason)
            {
                warnings.Add(KeptLine(reference.Section, reference.Key, reason, reference.Rule.Closed));
                continue;
            }
            commands.Add(EditCommand.SetValueAt(reference.Section, reference.Key, reference.Line, reference.Index,
                new StringValue(name)));
            if (!changes.Contains(reference.Section))
                changes.Add(reference.Section);
        }
    }

    /// <summary>The warning of a line that names the old name and that the editor cannot change.</summary>
    /// <param name="closed">True when the save stops at a line with a name that the game data does not have.</param>
    private static Diagnostic KeptLine(SectionRef section, string key, string reason, bool closed) =>
        Diagnostic.Warning(section.Path,
            $"{section.Id}: the editor cannot change the '{key}' line: {reason} The line names the old name" +
            (closed ? ", and the save stops until you fix it." : ".")) with { Target = section, Key = key };

    /// <summary>The <c>[Voice]</c> sections with <c>extend</c> in the files of the active mod that name a voice: the
    /// sections that add lines to the voice, and the sections before the voice that the game drops.</summary>
    private static IEnumerable<SectionRef> Extends(EditSession session, Mod active, Voice voice) =>
        voice.Extends.Concat(session.Voices.Drops
                .Where(d => d.Kind == VoiceDropKind.UnknownExtend &&
                            FLHash.CreateID(d.Name) == FLHash.CreateID(voice.Nickname))
                .Select(d => d.Section))
            .Where(s => ContentPaths.IsOwnFile(s.Path, active.Id)).Distinct();

    /// <summary>Adds the commands that move a binary file of the active mod to a new path, or refuses the plan when the
    /// active mod is in the OpenLancer repo. False after the refusal.</summary>
    private static bool MoveAsset(VoicePlan plan, Mod active, string from, string to, byte[] bytes,
        List<EditCommand> commands)
    {
        if (EditSession.AssetInRepo(active) is { } inRepo)
        {
            plan.Refuse(from, inRepo);
            return false;
        }
        commands.Add(EditCommand.SetAsset(from, null));
        commands.Add(EditCommand.NewAsset(to, bytes));
        plan.NewFiles = [to];
        plan.DeletedFiles = [from];
        return true;
    }
}
