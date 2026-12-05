using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;

namespace OpenLancer.Data.Audio;

/// <summary>The kind of a sound of the active mod. The <c>type</c> line of the sound gets the same word.</summary>
internal enum SoundKind
{
    /// <summary><c>type = voice</c>: the game plays the sound at the voice volume of its options.</summary>
    Voice,

    /// <summary><c>type = normal</c>: the game plays the sound at the sound effect volume of its options.</summary>
    Normal,
}

internal static partial class VoicePlans
{
    /// <summary>The detail code of a sound name that another sound or a file has.</summary>
    public const string SoundTaken = "SoundTaken";

    /// <summary>The volume of a new sound in dB, as the retail sounds of the room cutscenes.</summary>
    public const int DefaultSoundAttenuation = 0;

    /// <summary>The list of the sounds of W: the <c>[Sound]</c> sections of the sounds files.</summary>
    private const string SoundList = "sound";

    /// <summary>
    /// Plans a new sound of the active mod, as one entry of the edit history: "Create sound &lt;nickname&gt;". A room
    /// cutscene plays the sound through a SOUND entity whose template is the nickname.
    /// </summary>
    /// <remarks>The entry adds a <c>[Sound]</c> with <c>nickname</c>, <c>type</c>, <c>attenuation</c>, <c>file</c> and
    /// <c>is_2d</c> at the end of the sounds file of the mod (see <see cref="ContentPaths.SoundsFile"/>). The first sound
    /// makes the file and its <c>[Data] sounds</c> line. The entry also makes the WAV file beside the sounds file (see
    /// <see cref="ContentPaths.SoundAudioFile"/>) and writes the editor data of the sound to
    /// <c>audio\lines.json</c>.</remarks>
    /// <param name="nickname">The nickname of the new sound. It follows the rule of a line name.</param>
    /// <param name="audio">The audio of the sound, from the audio import.</param>
    /// <param name="transcript">What the sound says, or null. Only the editor shows it.</param>
    /// <param name="source">Where the audio comes from.</param>
    /// <param name="kind">The volume setting of the game that the sound uses.</param>
    /// <param name="is2d">True when the game plays the sound with no position in the room.</param>
    /// <param name="attenuation">The volume of the sound in dB, from <see cref="MinAttenuation"/> to 0.</param>
    public static VoicePlan CreateSound(EditSession session, string nickname, ImportedAudio audio, string? transcript,
        LineSource source, SoundKind kind = SoundKind.Voice, bool is2d = true, int attenuation = DefaultSoundAttenuation)
    {
        nickname = nickname.Trim();
        var plan = new VoicePlan($"Create sound {nickname}") { Audio = audio };
        if (ActiveModOf(session, plan) is not { } active || EntryProblem(plan, SoundWord, transcript, source, attenuation))
            return plan;
        if (SoundNameProblem(nickname) is { } nameProblem)
            return plan.Refuse("", nameProblem, detail: MissionErrors.NameInvalid);
        var path = ContentPaths.SoundsFile(active.Id);
        if (session.Lists.List(SoundList)?.Find(nickname) is { } taken)
        {
            var where = taken.Section is { } section ? $" in {section.Path}" : "";
            return plan.Refuse(path, $"The sound {taken.Value} exists{where}. A cutscene finds a sound by its name, so use " +
                                     "a new name.", taken.Section, SoundTaken);
        }
        var wav = ContentPaths.SoundAudioFile(active.Id, nickname);
        if (ContentPaths.Taken(session, wav))
        {
            return plan.Refuse(wav, $"The game or a mod has the file {wav}. A new sound needs a name with no such file.",
                detail: SoundTaken);
        }
        if (EditSession.AssetInRepo(active) is { } inRepo)
            return plan.Refuse(wav, inRepo);
        if (Entries([
                ("nickname", nickname),
                ("type", kind == SoundKind.Normal ? "normal" : "voice"),
                (AttenuationKey, attenuation.ToString(CultureInfo.InvariantCulture)),
                ("file", ContentPaths.DataValue(wav)!),
                ("is_2d", is2d ? "true" : "false"),
            ], out var lineError) is not { } entries)
            return plan.Refuse(path, lineError!);

        List<string> newFiles = [];
        List<string> changedFiles = [];
        if (AddToOwnFile(session, plan, active, path, EditSession.SoundsRole, SoundType, entries, newFiles, changedFiles)
            is not { } commands)
            return plan;
        commands.Add(EditCommand.NewAsset(wav, audio.Wav));
        newFiles.Add(wav);
        var entry = new AudioSoundEntry(nickname, Transcript(transcript), source, AudioTake.Of(audio));
        if (LinesCommand(session, plan, lines => lines.With(entry)) is not { } lines)
            return plan;
        commands.Add(lines);

        var sections = new List<Section>(session.WorkingSections(path) ?? [])
        {
            SectionEdits.Build(SoundType, entries),
        };
        var sound = new SectionRef(path, SectionIdentity.Of(sections, sections.Count - 1));
        plan.Sound = nickname;
        plan.NewFiles = newFiles;
        plan.ChangedFiles = changedFiles;
        plan.Adds = [sound];
        plan.SelectAfter = sound;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// The nickname and the section of a sound of the active mod, or null after a refusal of the plan: W has no such
    /// sound, the sound is a sound of the base game or of a lower mod, or it is not in the whole sounds file of the mod
    /// (see <see cref="ContentPaths.SoundsFile"/>), or that file is read-only.
    /// </summary>
    /// <param name="stays">What a sound of a lower layer does in the message, for example "keeps its name".</param>
    /// <param name="verb">The edit of the editor in the message, for example "renames".</param>
    private static (string Name, SectionRef Section)? OwnSound(EditSession session, VoicePlan plan, Mod active,
        string nickname, string stays, string verb)
    {
        if (session.Lists.List(SoundList)?.Find(nickname.Trim()) is not { Section: { } section } found)
        {
            plan.Refuse("", $"The game data has no sound {nickname.Trim()}.", detail: MissionErrors.ItemNotFound);
            return null;
        }
        if (found.Origin != ValueOrigin.ActiveMod)
        {
            plan.Refuse(section.Path, LowerSoundText(found.Origin, found.ModId, stays), section, BaseGameSound);
            return null;
        }
        var own = ContentPaths.SoundsFile(active.Id);
        if (!VfsPath.Comparer.Equals(section.Path, own) || session.OpenDocument(own) is not { IsWholeFile: true } document)
        {
            plan.Refuse(section.Path, $"The sound {found.Value} is in {section.Path}. The editor {verb} a sound of the mod " +
                                      $"only in the whole file {own}.", section, NotOwnFile);
            return null;
        }
        if (document.ReadOnlyReason is { } locked)
        {
            plan.Refuse(own, $"{SceneSections.FileName(own)}: {locked}", section);
            return null;
        }
        return (found.Value, section);
    }

    /// <summary>
    /// Why the active mod cannot rename or delete a sound of a sounds file, or null. The sound page shows the reason.
    /// The reason is the first refusal that the plans of a sound give: the profile is read-only or has no active mod,
    /// the list of the sounds does not keep the sound, the sound is a sound of the base game or of a lower mod, or it is
    /// not in the whole sounds file of the mod that the editor can change. A patch can still change the fields of a
    /// sound of a lower layer.
    /// </summary>
    public static string? SoundLockReason(EditSession session, string nickname)
    {
        var plan = new VoicePlan("");
        if (ActiveModOf(session, plan) is { } active && OwnSound(session, plan, active, nickname, "stays", "changes") != null)
            return null;
        // The message of the plan names only the edit of the plan, and the page has two of them.
        var refusal = plan.Refusals[0];
        return refusal.Rule == BaseGameSound && session.Lists.List(SoundList)?.Find(nickname.Trim()) is { } lower
            ? $"A mod cannot rename or delete a sound of {OwnerOf(lower.Origin, lower.ModId)}."
            : refusal.Message;
    }

    /// <summary>The WAV file of a sound of the active mod that goes with the sound: the file at the path of its name
    /// (see <see cref="ContentPaths.SoundAudioFile"/>) when its <c>file</c> line names that path and the lower layer
    /// has no file there. Null for a file line that names another file.</summary>
    private static string? SoundWav(EditSession session, Mod active, SectionRef section, string name)
    {
        var wav = ContentPaths.SoundAudioFile(active.Id, name);
        var file = session.Get(section)?.Entries.FirstOrDefault(e => e.Name.Equals(FileKey, StringComparison.OrdinalIgnoreCase))
            ?.Values.FirstOrDefault()?.ToString();
        return file != null && session.DataPath(file) is { } path && VfsPath.Comparer.Equals(VfsPath.Normalize(path), wav) &&
               !session.LowerLayerHas(wav)
            ? wav
            : null;
    }

    /// <summary>Why a text cannot be the nickname of a new sound, or null. The name follows the rule of a line name,
    /// and it cannot be a device name of Windows, because the WAV file of the sound has the name.</summary>
    internal static string? SoundNameProblem(string name) =>
        NameRuleProblem(name, SoundWord) ?? (InstallPaths.IsDeviceName(name)
            ? $"Windows uses the name {name} for a device, so the game cannot have the file {name}.wav. Use another name."
            : null);
}
