using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;

namespace OpenLancer.Data.Audio;

internal static partial class VoicePlans
{
    /// <summary>
    /// Plans the delete of voices, comm lines and sounds of the active mod, as one entry of the edit history: "Delete
    /// voice &lt;name&gt;", "Delete comm line &lt;name&gt;" or "Delete sound &lt;name&gt;", with "and n more" for more
    /// items. Each item goes with its parts, as a GameObject goes with its children in Unity.
    /// </summary>
    /// <remarks>
    /// <para>A voice goes with its <c>[Voice]</c>, the <c>[Sound]</c> sections after it (its comm lines), each
    /// <c>[Voice]</c> with <c>extend</c> of the files of the mod that names it with its <c>[Sound]</c> sections, its bank
    /// and the entries of its lines in <c>audio\lines.json</c>. A comm line goes with its <c>[Sound]</c>, its leaf and
    /// its entry. A bank without leaves goes. A sound goes with its <c>[Sound]</c>, its WAV file when its <c>file</c>
    /// line names the WAV file of its name (see <see cref="ContentPaths.SoundAudioFile"/>), and its entry. When the
    /// voices file or the sounds file of the mod has no sections after the delete, the file goes with its
    /// <c>[Data]</c> line. A file of entries without entries goes too.</para>
    /// <para>A line that names an item that goes keeps the name and shows "Missing", as a reference to a deleted object
    /// does in Unity. For a voice, these are the voice values of the mission scripts and the mission lines that name its
    /// comm lines. For a comm line, these are the
    /// mission lines that name the line of its voice (see <see cref="MissionReferences.OfVoice"/>). The save stops at
    /// these lines. For a sound, these are the sound values of the mission scripts, where the save does not stop, and
    /// the lines of the data lists with a closed rule. A line of the
    /// data lists with an open rule, for example <c>[Object] voice</c>, gets a warning and no "Missing" mark. The game
    /// then plays no sound for it. A delete with "Missing" lines, warnings or mentions needs a confirmation.</para>
    /// <para>A voice, a comm line or a sound of the base game or of a lower mod cannot go.</para>
    /// </remarks>
    /// <param name="banks">The codec that reads and writes the bank of a voice that loses lines.</param>
    /// <param name="targets">The voices, the comm lines and the sounds. A line of a voice that goes is a part of the
    /// voice.</param>
    public static VoicePlan Delete(EditSession session, IVoiceBankCodec banks, IReadOnlyList<VoiceItem> targets)
    {
        var plan = new VoicePlan("Delete");
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (targets.Count == 0)
            return plan.Refuse("", "Name at least one voice, comm line or sound to delete.");
        var voices = new List<Voice>();
        var lines = new List<(Voice Voice, VoiceLine Line)>();
        var sounds = new List<(string Name, SectionRef Section)>();
        var labels = new List<string>();
        foreach (var target in targets)
        {
            switch (target.Kind)
            {
                case VoiceItemKind.Voice:
                    if (OwnVoice(session, plan, active, target.Name, "remove") is not { } voice)
                        return plan;
                    if (voices.Any(v => v.Section.Equals(voice.Section)))
                        continue;
                    voices.Add(voice);
                    labels.Add($"voice {voice.Nickname}");
                    break;
                case VoiceItemKind.Line:
                    if (FindLine(session, plan, target.Voice ?? "", target.Name) is not ({ } owner, { } line) ||
                        RefuseLowerLine(plan, owner, line, "stays") || RefuseLineFile(session, plan, active, owner, line))
                        return plan;
                    if (lines.Any(l => l.Line.Section.Equals(line.Section)))
                        continue;
                    lines.Add((owner, line));
                    labels.Add($"comm line {line.Name}");
                    break;
                default:
                    if (OwnSound(session, plan, active, target.Name, "stays", "deletes") is not ({ } name, { } section))
                        return plan;
                    if (sounds.Any(s => s.Section.Equals(section)))
                        continue;
                    sounds.Add((name, section));
                    labels.Add($"sound {name}");
                    break;
            }
        }
        plan.Label = $"Delete {labels[0]}" + (labels.Count > 1 ? $" and {labels.Count - 1} more" : "");
        lines.RemoveAll(l => voices.Any(v => v.Section.Equals(l.Voice.Section)));

        if (DeletedSections(session, plan, active, voices, lines, sounds) is not { } deletes)
            return plan;
        var commands = new List<EditCommand>();
        List<string> changedFiles = [];
        List<string> deletedFiles = [];
        DeleteSections(session, active, deletes, commands, changedFiles, deletedFiles);
        if (!DeleteAudio(session, banks, plan, active, voices, lines, sounds, commands, changedFiles, deletedFiles) ||
            !ChangeEntries(session, plan, entries => DeletedEntries(entries, voices, lines, sounds), commands))
            return plan;

        var warnings = new List<Diagnostic>();
        var missing = new List<MissingReference>();
        foreach (var voice in voices)
            GoneReferences(session, VoiceList, "voice", voice.Nickname, warnings, missing);
        foreach (var (name, _) in sounds)
            GoneReferences(session, SoundList, "sound", name, warnings, missing);
        var references = session.Missions.References;
        var missionMissing = new List<ResultMissing>(references.Missing(MissionReferences.VoiceKinds,
            voices.Select(v => v.Nickname)));
        // The comm lines of a voice that goes go with it, so the mission lines that name them show "Missing" too.
        var goneLines = voices.Select(v => (Voice: v, Names: v.Lines.Select(l => l.Name)))
            .Concat(lines.GroupBy(l => l.Voice.Section)
                .Select(g => (Voice: g.First().Voice, Names: g.Select(l => l.Line.Name))));
        foreach (var (voice, names) in goneLines)
        {
            missionMissing.AddRange(references.Missing(MissionReferences.CommLineKinds, names,
                references.OfVoice(voice.Nickname)));
        }
        // The mission checks do not check sound names, so the save does not stop at such a line.
        missionMissing.AddRange(references.Missing(MissionReferences.SoundKinds, sounds.Select(s => s.Name))
            .Select(m => m with { Consequence = "The game plays no sound for this line.", BlocksSave = false }));

        // The mentions name only voices and sounds. A comm line name is a name in one voice, so a text that names it can
        // name a line of another voice. The files of the sections that go, and the files that the plan reports, are left
        // out.
        var told = deletes.Select(d => d.Section.Path).Concat(missing.Select(m => m.Reference.Section.Path))
            .Concat(warnings.Select(w => w.Source)).Select(p => VfsPath.Normalize(p) ?? p).ToHashSet(VfsPath.Comparer);
        plan.Mentions = voices.Select(v => v.Nickname).Concat(sounds.Select(s => s.Name))
            .SelectMany(name => session.StoryMentions(name)
                .Where(m => !told.Contains(VfsPath.Normalize(m.Path) ?? m.Path))
                .Select(m => new NamedMention(name, m.Path, m.Count)))
            .ToList();
        plan.Deletes = deletes;
        plan.Missing = missing;
        plan.MissionMissing = missionMissing.Distinct().ToList();
        plan.Warnings = warnings;
        plan.ChangedFiles = changedFiles.Distinct(VfsPath.Comparer).ToList();
        plan.DeletedFiles = deletedFiles;
        plan.NeedsConfirmation = missing.Count > 0 || plan.MissionMissing.Count > 0 || warnings.Count > 0 ||
                                 plan.Mentions.Count > 0;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>True after a refusal of the plan for a comm line that the editor cannot delete: its voice is not in the
    /// voices file of the mod, or the line is in a section that the editor cannot change.</summary>
    private static bool RefuseLineFile(EditSession session, VoicePlan plan, Mod active, Voice voice, VoiceLine line)
    {
        if (OwnFileProblem(session, active, voice) is { } fileProblem)
            plan.Refuse(voice.Section.Path, fileProblem, voice.Section, NotOwnFile);
        else if (session.Get(line.Section)?.ReadOnlyReason is { } locked)
            plan.Refuse(line.Section.Path, $"{SceneSections.FileName(line.Section.Path)}: {locked}", line.Section);
        else
            return false;
        return true;
    }

    /// <summary>
    /// The sections that a delete removes, the targets first, or null after a refusal of the plan: a <c>[Voice]</c> with
    /// <c>extend</c> that names a voice that goes is in a section that the editor cannot change.
    /// </summary>
    private static List<PlannedDelete>? DeletedSections(EditSession session, VoicePlan plan, Mod active,
        List<Voice> voices, List<(Voice Voice, VoiceLine Line)> lines, List<(string Name, SectionRef Section)> sounds)
    {
        var deletes = new List<PlannedDelete>();
        deletes.AddRange(voices.Select(v => new PlannedDelete(v.Section, 0, DeleteReason.Target, null)));
        deletes.AddRange(lines.Select(l => new PlannedDelete(l.Line.Section, 0, DeleteReason.Target, null)));
        deletes.AddRange(sounds.Select(s => new PlannedDelete(s.Section, 0, DeleteReason.Target, null)));
        foreach (var voice in voices)
        {
            deletes.AddRange(BlockSounds(session, voice.Section)
                .Select(s => new PlannedDelete(s, 0, DeleteReason.Cascade, null)));
            foreach (var extend in Extends(session, active, voice))
            {
                if (session.Get(extend)?.ReadOnlyReason is { } locked)
                {
                    plan.Refuse(extend.Path, $"{extend.Id}: the editor cannot delete this section: {locked} It adds lines " +
                                             $"to the voice {voice.Nickname}.", extend);
                    return null;
                }
                deletes.Add(new PlannedDelete(extend, 0, DeleteReason.Cascade, $"extend = {voice.Nickname}"));
                deletes.AddRange(BlockSounds(session, extend)
                    .Select(s => new PlannedDelete(s, 0, DeleteReason.Cascade, null)));
            }
        }
        return deletes.DistinctBy(d => d.Section).ToList();
    }

    /// <summary>The <c>[Sound]</c> sections that the game files under a <c>[Voice]</c>: the sections after it, up to the
    /// next <c>[Voice]</c>.</summary>
    private static IEnumerable<SectionRef> BlockSounds(EditSession session, SectionRef voice)
    {
        var all = session.Sections(voice.Path);
        var start = -1;
        for (var i = 0; i < all.Count && start < 0; i++)
        {
            if (all[i].Equals(voice))
                start = i;
        }
        if (start < 0)
            return [];
        return all.Take(BlockEnd(all, voice)).Skip(start + 1)
            .Where(s => s.Id.Type.Equals(SoundType, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Adds the commands that remove the sections of a delete. The sections of each file go from the last to the first,
    /// so a <c>[Sound]</c> without a key keeps its ordinal until it goes. When the voices file or the sounds file of the
    /// mod loses each section, the file goes with the <c>[Data]</c> line of the mod that names it. A file that no such
    /// line names keeps its place without sections.
    /// </summary>
    private static void DeleteSections(EditSession session, Mod active, List<PlannedDelete> deletes,
        List<EditCommand> commands, List<string> changedFiles, List<string> deletedFiles)
    {
        var ownFiles = new[]
        {
            (Path: ContentPaths.VoicesFile(active.Id), Role: EditSession.VoicesRole),
            (Path: ContentPaths.SoundsFile(active.Id), Role: EditSession.SoundsRole),
        };
        foreach (var file in deletes.GroupBy(d => d.Section.Path, VfsPath.Comparer))
        {
            var order = session.Sections(file.Key).ToList();
            var gone = file.Select(d => d.Section).ToHashSet();
            var own = ownFiles.FirstOrDefault(f => VfsPath.Comparer.Equals(f.Path, file.Key));
            if (own.Path != null && order.All(gone.Contains) && !session.LowerLayerHas(own.Path) &&
                OwnDataLine(session, own.Role, own.Path) is { } line)
            {
                commands.Add(EditCommand.DeleteFile(own.Path));
                commands.Add(FreelancerIniData.RemoveLine(line.Key, line.Path));
                deletedFiles.Add(own.Path);
                changedFiles.Add(ModOverlay.FreelancerIniPath);
                continue;
            }
            foreach (var delete in file.OrderByDescending(d => order.IndexOf(d.Section)))
                commands.Add(EditCommand.DeleteSection(delete.Section));
        }
    }

    /// <summary>The <c>[Data]</c> line of the active mod with a role that names a file, or null. Null too when the
    /// editor cannot change the lines (see <see cref="FreelancerIniData.Refusal"/>).</summary>
    private static DataLine? OwnDataLine(EditSession session, string role, string path)
    {
        if (session.DataLines is not { Refusal: null } data || ContentPaths.DataValue(path) is not { } value)
            return null;
        var at = data.IndexOf(role, value);
        return at < 0 ? null : data.Lines[at];
    }

    /// <summary>
    /// Adds the commands that remove the audio of a delete: the bank of each voice, the leaves of the lines, and the WAV
    /// file of each sound. A bank without leaves goes. A bank of a lower layer stays, because it is not a file of the
    /// mod. False after a refusal of the plan: a bank does not read, or the active mod is in the OpenLancer repo.
    /// </summary>
    private static bool DeleteAudio(EditSession session, IVoiceBankCodec banks, VoicePlan plan, Mod active,
        List<Voice> voices, List<(Voice Voice, VoiceLine Line)> lines, List<(string Name, SectionRef Section)> sounds,
        List<EditCommand> commands, List<string> changedFiles, List<string> deletedFiles)
    {
        foreach (var voice in voices)
        {
            var bank = VoiceBankFormat.BankPath(voice.Nickname);
            if (OwnAsset(session, bank) && !DeleteAsset(plan, active, bank, commands, deletedFiles))
                return false;
        }
        foreach (var group in lines.GroupBy(l => l.Voice.Section).Select(g => g.ToList()))
        {
            var voice = group[0].Voice;
            var bank = VoiceBankFormat.BankPath(voice.Nickname);
            if (session.LowerLayerHas(bank))
                continue;
            if (ReadBank(session, banks, plan, voice, out var old) is not { } leaves)
                return false;
            var hashes = group.Select(l => l.Line.Hash).ToHashSet();
            var kept = leaves.Where(l => VoiceBankFormat.LeafHash(l.Name) is not { } hash || !hashes.Contains(hash)).ToList();
            if (old == null || kept.Count == leaves.Count)
                continue;
            if (kept.Count == 0)
            {
                if (!DeleteAsset(plan, active, bank, commands, deletedFiles))
                    return false;
            }
            else if (WriteBank(banks, plan, active, voice, old, kept, [], changedFiles) is { } write)
                commands.Add(write);
            else
                return false;
        }
        foreach (var (name, section) in sounds)
        {
            if (SoundWav(session, active, section, name) is { } wav && OwnAsset(session, wav) &&
                !DeleteAsset(plan, active, wav, commands, deletedFiles))
                return false;
        }
        return true;
    }

    /// <summary>True when W has a binary file at a path and the lower layer has none, so the file is a file of the
    /// active mod.</summary>
    private static bool OwnAsset(EditSession session, string path) =>
        !session.LowerLayerHas(path) && VfsPath.Normalize(path) is { } normal && session.HasFile(normal);

    /// <summary>Adds the command that deletes a binary file of the active mod, or refuses the plan when the active mod
    /// is in the OpenLancer repo. False after the refusal.</summary>
    private static bool DeleteAsset(VoicePlan plan, Mod active, string path, List<EditCommand> commands,
        List<string> deletedFiles)
    {
        if (EditSession.AssetInRepo(active) is { } inRepo)
        {
            plan.Refuse(path, inRepo);
            return false;
        }
        commands.Add(EditCommand.SetAsset(path, null));
        deletedFiles.Add(path);
        return true;
    }

    /// <summary>The entries of <c>audio\lines.json</c> without the entries of the items of a delete.</summary>
    private static AudioLines DeletedEntries(AudioLines entries, List<Voice> voices, List<(Voice Voice, VoiceLine Line)> lines,
        List<(string Name, SectionRef Section)> sounds)
    {
        entries = voices.Aggregate(entries, (e, v) => e.WithoutVoice(v.Nickname));
        entries = lines.Aggregate(entries, (e, l) => e.WithoutLine(l.Voice.Nickname, l.Line.Name));
        return sounds.Aggregate(entries, (e, s) => e.WithoutSound(s.Name));
    }

    /// <summary>
    /// Adds what happens to each line of the data lists that names a voice or a sound that goes. A line with a closed
    /// rule shows "Missing", and the save stops at it. A line with an open rule gets a warning, because the game reads
    /// the name without the list. The game then plays no sound for it.
    /// </summary>
    /// <param name="what">The word of the item in the warning: "voice" or "sound".</param>
    private static void GoneReferences(EditSession session, string list, string what, string name,
        List<Diagnostic> warnings, List<MissingReference> missing)
    {
        foreach (var reference in session.Lists.ReferencesTo(list, name))
        {
            if (reference.Rule.Closed)
            {
                missing.Add(new MissingReference(reference, reference.Rule.ConsequenceText, true));
                continue;
            }
            var section = reference.Section;
            var message = SceneSections.Is(section.Id.Type, SceneSections.ObjectType) && section.Id.Key is { } nickname
                ? $"The object {nickname} keeps the {what} {name}, which is gone. The object then plays no sound."
                : $"{section.Id}: the '{reference.Key}' line keeps the {what} {name}, which is gone. The game then plays " +
                  "no sound for this line.";
            warnings.Add(Diagnostic.Warning(section.Path, message) with { Target = section, Key = reference.Key });
        }
    }
}
