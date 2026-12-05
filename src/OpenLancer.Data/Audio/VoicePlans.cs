using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LibreLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;

namespace OpenLancer.Data.Audio;

/// <summary>
/// The plan of a voice command (see <see cref="VoicePlans"/>): what the command adds and changes, and the files that it
/// makes or changes. A plan with a refusal has no command.
/// </summary>
/// <remarks>A plan reads W when it is made. Its command runs only while W and the text are as the plan read them, so
/// make the plan and run it at once.</remarks>
internal sealed class VoicePlan : EditPlan
{
    internal VoicePlan(string label) : base(label)
    {
    }

    /// <summary>The nickname of the voice of the command, or null for a sound or when the plan refuses.</summary>
    public string? Voice { get; internal set; }

    /// <summary>The name of the comm line that the command adds or changes, or null.</summary>
    public string? Line { get; internal set; }

    /// <summary>The nickname of the sound that the command makes, or null.</summary>
    public string? Sound { get; internal set; }

    /// <summary>The imported audio that the command writes, or null when the plan takes no audio. A plan that refuses
    /// keeps the audio that it was given, so a caller can still show the numbers of the take.</summary>
    public ImportedAudio? Audio { get; internal set; }

    /// <summary>The install paths of the files that the command makes: the voices file or the sounds file of the mod, a
    /// bank, or the WAV file of a sound.</summary>
    public IReadOnlyList<string> NewFiles { get; internal set; } = [];

    /// <summary>The install paths of the files that the command changes as a whole: a bank, or
    /// <c>EXE\freelancer.ini</c> for a new or a removed <c>[Data]</c> line. The sections that it changes are in
    /// <see cref="EditPlan.Changes"/>.</summary>
    public IReadOnlyList<string> ChangedFiles { get; internal set; } = [];

    /// <summary>The install paths of the files that the command deletes: the old bank of a voice or the old WAV file of
    /// a sound after a rename, and the bank, the WAV file, the voices file or the sounds file of a delete.</summary>
    public IReadOnlyList<string> DeletedFiles { get; internal set; } = [];

    /// <summary>Gives the plan a refusal, so it cannot run.</summary>
    /// <param name="detail">The detail code of the error, or null for <see cref="EditPlan.PlanRefused"/>.</param>
    internal VoicePlan Refuse(string path, string message, SectionRef? target = null, string? detail = null)
    {
        Command = null;
        Refusals = [Diagnostic.Error(path, message) with { Target = target, Rule = detail }];
        return this;
    }
}

/// <summary>
/// The plans of the voices, the comm lines and the sounds of the active mod (content phase C8). They make a voice, add a
/// comm line with its audio, change a line and make a sound. They also rename and delete these items. Each plan gives
/// one command, which runs as one entry of the edit history, also when it changes the voices file,
/// <c>freelancer.ini</c>, a bank and <c>audio\lines.json</c> together.
/// </summary>
/// <remarks>
/// <para>The voices of the mod are in one whole file, <c>DATA\MODS\&lt;mod id&gt;\AUDIO\voices.ini</c> (see
/// <see cref="ContentPaths.VoicesFile"/>). A <c>[Data] voices</c> line of <c>freelancer.ini</c> names it (see
/// <see cref="FreelancerIniData"/>). Each <c>[Sound]</c> after a <c>[Voice]</c> is a comm line of that voice.</para>
/// <para>Retail facts: the game finds the bank of a voice only at <c>DATA\AUDIO\&lt;voice&gt;.utf</c>, and the leaf of
/// a line is <c>0x</c> and the FLHash of its name (see <see cref="VoiceBankFormat"/>). The game keeps the first voice
/// of a nickname and the first line of a hash in a voice. The save keeps the voice of the player in 32 bytes, so a
/// voice name has at most 31 characters. Male retail voices use the head and body animations of
/// <see cref="MaleScripts"/>, and female voices those of <see cref="FemaleScripts"/>.</para>
/// <para>A voice or a line of the base game or of a lower mod cannot change. The game reads the lines of such a voice
/// only from its own bank, in a lower layer.</para>
/// </remarks>
internal static partial class VoicePlans
{
    /// <summary>The detail code of a voice name that another voice has.</summary>
    public const string VoiceTaken = "VoiceTaken";

    /// <summary>The detail code of a voice whose bank path a file has.</summary>
    public const string BankTaken = "BankTaken";

    /// <summary>The detail code of a request with a face and a voice to copy.</summary>
    public const string FaceAndLike = "FaceAndLike";

    /// <summary>The detail code of a line name that the voice has.</summary>
    public const string LineTaken = "LineTaken";

    /// <summary>The detail code of a line name with the FLHash of another line of the voice.</summary>
    public const string HashTaken = "HashTaken";

    /// <summary>The detail code of a new line for a voice of the base game or of a lower mod.</summary>
    public const string BaseGameVoice = "BaseGameVoice";

    /// <summary>The detail code of a change of a line of the base game or of a lower mod.</summary>
    public const string BaseGameLine = "BaseGameLine";

    /// <summary>The detail code of a voice of the active mod outside its voices file.</summary>
    public const string NotOwnFile = "NotOwnFile";

    /// <summary>The detail code of a bank of the active mod that does not read.</summary>
    public const string BankUnreadable = "BankUnreadable";

    /// <summary>The detail code of a speech service source without the name of the service.</summary>
    public const string SpeechServiceMissing = "SpeechServiceMissing";

    /// <summary>The detail code of a rename of a sound of the base game or of a lower mod.</summary>
    public const string BaseGameSound = "BaseGameSound";

    /// <summary>The detail code of a change that gives no value.</summary>
    public const string NothingToSet = "NothingToSet";

    /// <summary>The volume of a new line in dB, as most retail mission lines.</summary>
    public const int DefaultAttenuation = -6;

    /// <summary>The lowest volume of a line in dB.</summary>
    public const int MinAttenuation = -30;

    /// <summary>The most characters of a voice name.</summary>
    public const int MaxVoiceName = 31;

    /// <summary>The most characters of a line name.</summary>
    public const int MaxLineName = 63;

    private const string VoiceType = "Voice";
    private const string SoundType = "Sound";
    private const string LineWord = "comm line";
    private const string SoundWord = "sound";
    private const string ScriptKey = "script";
    private const string AttenuationKey = "attenuation";

    /// <summary>The <c>script</c> lines of a male voice: the head and the body animation of the comm window.</summary>
    internal static readonly IReadOnlyList<string> MaleScripts =
        ["SC_MLHEAD_MOTION_WALLA_CASL_000LV_XA_%", "SC_MLBODY_CHRB_IDLE_SMALL_000LV_XA_07"];

    /// <summary>The <c>script</c> lines of a female voice.</summary>
    internal static readonly IReadOnlyList<string> FemaleScripts =
        ["SC_FMHEAD_MOTION_WALLA_CASL_000LV_XA_%", "SC_FMBODY_CHRB_IDLE_SMALL_000LV_XA_05"];

    /// <summary>The form of a voice name as a regular expression: a letter, then at most 30 letters, digits and
    /// <c>_</c>. The schema of an agent tool gives it, so it is also a pattern of JSON Schema.</summary>
    public const string VoiceNameForm = "^[A-Za-z][A-Za-z0-9_]{0,30}$";

    /// <summary>The form of the name of a comm line or a sound as a regular expression: 1 to 63 letters, digits,
    /// <c>_</c> and <c>-</c>. The schema of an agent tool gives it, so it is also a pattern of JSON Schema.</summary>
    public const string LineNameForm = "^[A-Za-z0-9_-]{1,63}$";

    [GeneratedRegex(VoiceNameForm)]
    private static partial Regex VoiceNamePattern();

    [GeneratedRegex(LineNameForm)]
    private static partial Regex LineNamePattern();

    /// <summary>
    /// Plans a new voice of the active mod, as one entry of the edit history: "Create voice &lt;nickname&gt;". The voice
    /// has no lines and no bank yet.
    /// </summary>
    /// <remarks>The entry adds a <c>[Voice]</c> with the nickname and the <c>script</c> lines at the end of the voices
    /// file of the mod. The first voice makes the file and its <c>[Data] voices</c> line. A mod of format version 1
    /// cannot have the line, so the plan refuses with <see cref="FreelancerIniData.FormatTooOld"/>.</remarks>
    /// <param name="nickname">The nickname of the new voice. The help proposes the mod id and <c>_</c> as its
    /// start.</param>
    /// <param name="face">The face in the comm window: male, female or none. Null gives a male face, or the face of
    /// <paramref name="like"/>.</param>
    /// <param name="like">A voice whose <c>script</c> lines the new voice copies, or null.</param>
    /// <exception cref="ArgumentException">The face is <see cref="VoiceFace.Other"/>.</exception>
    public static VoicePlan CreateVoice(EditSession session, string nickname, VoiceFace? face = null, string? like = null)
    {
        if (face == VoiceFace.Other)
            throw new ArgumentException("A new voice has a male face, a female face or no face.", nameof(face));
        nickname = nickname.Trim();
        var plan = new VoicePlan($"Create voice {nickname}");
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (face != null && like != null)
            return plan.Refuse("", "Give a face or a voice to copy, not both.", detail: FaceAndLike);
        if (VoiceNameProblem(nickname) is { } nameProblem)
            return plan.Refuse("", nameProblem, detail: MissionErrors.NameInvalid);
        var path = ContentPaths.VoicesFile(active.Id);
        if (session.Voices.Find(nickname) is { } taken)
        {
            return plan.Refuse(path, $"The voice {taken.Nickname} exists in {taken.Section.Path}. " +
                                     "The game keeps only the first voice of a name, so use a new name.", taken.Section,
                VoiceTaken);
        }
        var bank = VoiceBankFormat.BankPath(nickname);
        if (ContentPaths.Taken(session, bank))
        {
            return plan.Refuse(bank, $"The game or a mod has the file {bank}. A new voice needs a name with no such file.",
                detail: BankTaken);
        }
        if (Entries([("nickname", nickname)], out var lineError) is not { } entries)
            return plan.Refuse(path, lineError!);
        if (like != null)
        {
            if (session.Voices.Find(like.Trim()) is not { } model || session.Get(model.Section) is not { } view)
            {
                return plan.Refuse(path, $"The game data has no voice {like.Trim()}. Give the name of a voice to copy.",
                    detail: MissionErrors.ItemNotFound);
            }
            entries.AddRange(view.Entries.Where(e => e.Name.Equals(ScriptKey, StringComparison.OrdinalIgnoreCase)));
        }
        else
        {
            var scripts = face switch
            {
                VoiceFace.Female => FemaleScripts,
                VoiceFace.None => [],
                _ => MaleScripts,
            };
            entries.AddRange(Entries(scripts.Select(s => (ScriptKey, s)), out _)!);
        }

        List<string> newFiles = [];
        List<string> changedFiles = [];
        if (AddToOwnFile(session, plan, active, path, EditSession.VoicesRole, VoiceType, entries, newFiles, changedFiles)
            is not { } commands)
            return plan;

        var voice = new SectionRef(path, new SectionIdentity(VoiceType, nickname));
        plan.Voice = nickname;
        plan.NewFiles = newFiles;
        plan.ChangedFiles = changedFiles;
        plan.Adds = [voice];
        plan.SelectAfter = voice;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Plans a new comm line of a voice of the active mod, as one entry of the edit history: "Add comm line
    /// &lt;line&gt;".
    /// </summary>
    /// <remarks>The entry adds a <c>[Sound]</c> with <c>msg</c> and <c>attenuation</c> after the last line of the
    /// voice, so the game files it under the voice. It adds the leaf <c>0x&lt;hash&gt;</c> with the audio to the bank of
    /// the voice, and it makes the bank for the first line. A leaf of the bank with the hash of the line takes the
    /// audio. The entry also writes the editor data of the line to <c>audio\lines.json</c>.</remarks>
    /// <param name="banks">The codec that reads and writes the bank.</param>
    /// <param name="voice">The nickname of a voice of the active mod.</param>
    /// <param name="line">The name of the line, or null for the first free name <c>&lt;voice&gt;_&lt;nn&gt;</c>.</param>
    /// <param name="audio">The audio of the line, from the audio import.</param>
    /// <param name="transcript">What the line says, or null. Only the editor shows it.</param>
    /// <param name="source">Where the audio comes from.</param>
    /// <param name="attenuation">The volume of the line in dB, from <see cref="MinAttenuation"/> to 0.</param>
    public static VoicePlan AddLine(EditSession session, IVoiceBankCodec banks, string voice, string? line,
        ImportedAudio audio, string? transcript, LineSource source, int attenuation = DefaultAttenuation)
    {
        var plan = new VoicePlan("Add comm line") { Audio = audio };
        if (ActiveModOf(session, plan) is not { } active || EntryProblem(plan, LineWord, transcript, source, attenuation))
            return plan;
        if (session.Voices.Find(voice.Trim()) is not { } found)
            return plan.Refuse("", $"The game data has no voice {voice.Trim()}.", detail: MissionErrors.ItemNotFound);
        if (found.Origin != ValueOrigin.ActiveMod)
        {
            return plan.Refuse(found.Section.Path,
                $"The voice {found.Nickname} is a voice of {OwnerOf(found.Origin, found.ModId)}. The game reads its comm lines only from its own file, " +
                "and a mod cannot add to that file. Make a voice with voice_create. For a line of the player, use Send " +
                "comm line from Player with a voice of the mod and a head.", found.Section, BaseGameVoice);
        }
        if (OwnFileProblem(session, active, found) is { } fileProblem)
            return plan.Refuse(found.Section.Path, fileProblem, found.Section, NotOwnFile);
        var name = line?.Trim() ?? FreeLineName(found);
        if (LineNameProblem(name) is { } nameProblem)
            return plan.Refuse(found.Section.Path, nameProblem, found.Section, MissionErrors.NameInvalid);
        if (RefuseTakenLine(plan, found, name))
            return plan;

        var path = found.Section.Path;
        if (Entries([("msg", name), (AttenuationKey, attenuation.ToString(CultureInfo.InvariantCulture))], out var lineError)
            is not { } entries)
            return plan.Refuse(path, lineError!);
        var (place, sound) = SoundPlace(session, found, entries);
        var all = session.Sections(path);
        var commands = new List<EditCommand>
        {
            place < all.Count
                ? EditCommand.InsertSection(path, SoundType, entries, all[place])
                : EditCommand.AddSection(path, SoundType, entries),
        };
        List<string> newFiles = [];
        List<string> changedFiles = [];
        if (ReadBank(session, banks, plan, found, out var old) is not { } leaves ||
            BankCommand(banks, plan, active, found, leaves, old, name, audio.Wav, newFiles, changedFiles) is not { } bank)
            return plan;
        commands.Add(bank);
        var entry = new AudioLineEntry(found.Nickname, name, Transcript(transcript), source, AudioTake.Of(audio));
        if (LinesCommand(session, plan, lines => lines.With(entry)) is not { } lines)
            return plan;
        commands.Add(lines);

        plan.Label = $"Add comm line {name}";
        plan.Voice = found.Nickname;
        plan.Line = name;
        plan.NewFiles = newFiles;
        plan.ChangedFiles = changedFiles;
        plan.Adds = [sound];
        plan.SelectAfter = sound;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Plans a change of a comm line of a voice of the active mod, as one entry of the edit history: "Change comm line
    /// &lt;line&gt;". The name stays, so the mission lines that name the line stay valid.
    /// </summary>
    /// <remarks>New audio takes the place of the leaf of the line in the bank, or it adds the leaf. A new volume sets
    /// the <c>attenuation</c> line. The entry of the line in <c>audio\lines.json</c> gets the new transcript, source and
    /// import. A line without an entry gets one.</remarks>
    /// <param name="banks">The codec that reads and writes the bank.</param>
    /// <param name="voice">The nickname of a voice of the active mod.</param>
    /// <param name="line">The name of a line of the voice.</param>
    /// <param name="audio">The new audio, or null to keep it.</param>
    /// <param name="transcript">The new transcript, or null to keep it. An empty text removes it.</param>
    /// <param name="attenuation">The new volume in dB, or null to keep it.</param>
    /// <param name="source">The new source, or null to keep it.</param>
    public static VoicePlan SetLine(EditSession session, IVoiceBankCodec banks, string voice, string line,
        ImportedAudio? audio = null, string? transcript = null, int? attenuation = null, LineSource? source = null)
    {
        var plan = new VoicePlan($"Change comm line {line.Trim()}") { Audio = audio };
        if (ActiveModOf(session, plan) is not { } active)
            return plan;
        if (audio == null && transcript == null && attenuation == null && source == null)
            return plan.Refuse("", "Give at least one value to change.", detail: NothingToSet);
        if (EntryProblem(plan, LineWord, transcript, source ?? LineSource.Recorded, attenuation ?? DefaultAttenuation))
            return plan;
        if (FindLine(session, plan, voice, line) is not ({ } found, { } kept) ||
            RefuseLowerLine(plan, found, kept, "keeps its audio"))
            return plan;
        if (OwnFileProblem(session, active, found) is { } fileProblem)
            return plan.Refuse(found.Section.Path, fileProblem, found.Section, NotOwnFile);

        var commands = new List<EditCommand>();
        List<SectionRef> changes = [];
        if (attenuation is { } volume && volume != kept.Attenuation)
        {
            commands.Add(EditCommand.SetLinesFromText(kept.Section, AttenuationKey,
                [volume.ToString(CultureInfo.InvariantCulture)]));
            changes.Add(kept.Section);
        }
        List<string> newFiles = [];
        List<string> changedFiles = [];
        if (audio != null)
        {
            if (ReadBank(session, banks, plan, found, out var old) is not { } leaves)
                return plan;
            // The same audio again does not change the bank.
            var hash = FLHash.CreateID(kept.Name);
            if (!leaves.Any(l => VoiceBankFormat.LeafHash(l.Name) == hash && l.Wav.AsSpan().SequenceEqual(audio.Wav)))
            {
                if (BankCommand(banks, plan, active, found, leaves, old, kept.Name, audio.Wav, newFiles, changedFiles) is
                    not { } bank)
                    return plan;
                commands.Add(bank);
            }
        }
        var entryChanged = false;
        var lines = LinesCommand(session, plan, file =>
        {
            var known = file.Find(found.Nickname, kept.Name);
            // A line without an entry gets one only for a value of the entry, not for a new volume.
            if (known == null && audio == null && transcript == null && source == null)
                return file;
            var old = known ?? new AudioLineEntry(found.Nickname, kept.Name, null, LineSource.Recorded, null);
            var entry = old with
            {
                Transcript = transcript == null ? old.Transcript : Transcript(transcript),
                Source = source ?? old.Source,
                Audio = audio == null ? old.Audio : AudioTake.Of(audio),
            };
            entryChanged = !entry.Equals(known);
            return file.With(entry);
        });
        if (lines == null)
            return plan;
        if (entryChanged)
            commands.Add(lines);
        if (commands.Count == 0)
        {
            return plan.Refuse(kept.Section.Path, $"The request changes nothing. The comm line {kept.Name} already has " +
                                                  "these values.", kept.Section, MarketPlans.NoChange);
        }

        plan.Label = $"Change comm line {kept.Name}";
        plan.Voice = found.Nickname;
        plan.Line = kept.Name;
        plan.NewFiles = newFiles;
        plan.ChangedFiles = changedFiles;
        plan.Changes = changes;
        plan.SelectAfter = kept.Section;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>Why a text cannot be the nickname of a new voice, or null.</summary>
    internal static string? VoiceNameProblem(string name)
    {
        if (name.Length is 0 or > MaxVoiceName || !VoiceNamePattern().IsMatch(name))
        {
            return "A voice name has letters, digits and '_', starts with a letter, and has at most 31 characters. The " +
                   "game makes a file name from it.";
        }
        return InstallPaths.IsDeviceName(name)
            ? $"Windows uses the name {name} for a device, so the game cannot have the file {name}.utf. Use another name."
            : null;
    }

    /// <summary>Why a text cannot be the name of a comm line, or null.</summary>
    internal static string? LineNameProblem(string name) => NameRuleProblem(name, LineWord);

    /// <summary>Why a text does not have the form of the name of a comm line or a sound, or null.</summary>
    /// <param name="what">The word of the item in the message: <see cref="LineWord"/> or <see cref="SoundWord"/>.</param>
    private static string? NameRuleProblem(string name, string what) =>
        name.Length is 0 or > MaxLineName || !LineNamePattern().IsMatch(name)
            ? $"A {what} name has letters, digits, '_' and '-', and at most 63 characters."
            : null;

    /// <summary>True after a refusal of the plan for a line name that the voice has, or whose FLHash another line of the
    /// voice has.</summary>
    private static bool RefuseTakenLine(VoicePlan plan, Voice voice, string name)
    {
        if (voice.Line(name) is not { } other)
            return false;
        if (other.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            plan.Refuse(voice.Section.Path, $"The voice {voice.Nickname} has the comm line {other.Name}. Use another name.",
                other.Section, LineTaken);
        }
        else
        {
            plan.Refuse(voice.Section.Path, $"The comm line {name} has the same hash as {other.Name} in the voice " +
                                            $"{voice.Nickname}. The game plays only one of them. Use another name.",
                other.Section, HashTaken);
        }
        return true;
    }

    /// <summary>The layer of an item in a message: "the base game" or "the mod &lt;id&gt;".</summary>
    internal static string OwnerOf(ValueOrigin origin, string? modId) =>
        origin == ValueOrigin.Base ? "the base game" : $"the mod {modId}";

    /// <summary>The voice and the comm line of W with these names, or null after a refusal of the plan: W has no such
    /// voice, or the voice has no such line.</summary>
    private static (Voice Voice, VoiceLine Line)? FindLine(EditSession session, VoicePlan plan, string voice, string line)
    {
        if (session.Voices.Find(voice.Trim()) is not { } found)
        {
            plan.Refuse("", $"The game data has no voice {voice.Trim()}.", detail: MissionErrors.ItemNotFound);
            return null;
        }
        if (found.Line(line.Trim()) is not { } kept)
        {
            plan.Refuse(found.Section.Path, $"The voice {found.Nickname} has no comm line {line.Trim()}.", found.Section,
                MissionErrors.ItemNotFound);
            return null;
        }
        return (found, kept);
    }

    /// <summary>True after a refusal of the plan for a voice of the base game or of a lower mod.</summary>
    /// <param name="verb">The edit in the message, for example "rename" or "remove".</param>
    private static bool RefuseLowerVoice(VoicePlan plan, Voice voice, string verb)
    {
        if (voice.Origin == ValueOrigin.ActiveMod)
            return false;
        plan.Refuse(voice.Section.Path, LowerVoiceText(voice, verb), voice.Section, BaseGameVoice);
        return true;
    }

    /// <summary>Why a mod cannot make an edit of a voice of the base game or of a lower mod.</summary>
    /// <param name="verb">The edit, for example "rename" or "remove".</param>
    private static string LowerVoiceText(Voice voice, string verb) =>
        $"The voice {voice.Nickname} is a voice of {OwnerOf(voice.Origin, voice.ModId)}. A mod cannot {verb} it.";

    /// <summary>Why a mod cannot make an edit of a comm line of a voice of the base game or of a lower mod.</summary>
    /// <param name="stays">What the line does, for example "keeps its name" or "stays".</param>
    private static string LowerLineText(Voice voice, string stays) => voice.Origin == ValueOrigin.Base
        ? $"A comm line of the base game {stays}. Its audio is in a file of the game."
        : $"A comm line of the mod {voice.ModId} {stays}. Its audio is in a file of that mod.";

    /// <summary>Why a mod cannot make an edit of a sound of the base game or of a lower mod.</summary>
    /// <param name="stays">What the sound does, for example "keeps its name" or "stays".</param>
    private static string LowerSoundText(ValueOrigin origin, string? modId, string stays) => origin == ValueOrigin.Base
        ? $"A sound of the base game {stays}. Its audio is in a file of the game."
        : $"A sound of the mod {modId} {stays}. Its audio is in a file of that mod.";

    /// <summary>
    /// Why the active mod cannot change a comm line of a voice of the base game or of a lower mod, or null for another
    /// section. The game reads the audio of such a line only from the bank of its voice. The field edits give this
    /// reason only for a line that a patch cannot find, because the reason of the patch layer does not tell the user
    /// why. The fields of a <c>[Voice]</c> and of a <c>[Sound]</c> of a sounds file of a lower layer stay open to a
    /// patch.
    /// </summary>
    public static string? LowerLineReason(EditSession session, SectionRef section) =>
        session.Voices.LineAt(section) is ({ Origin: not ValueOrigin.ActiveMod } owner, _)
            ? LowerLineText(owner, "stays as it is")
            : null;

    /// <summary>
    /// Why the active mod cannot change a voice and its lines, or null for a voice of the voices file of the active
    /// mod. The voice page shows a voice with a reason read-only. For a voice of the base game or of a lower mod, the
    /// reason names only the edits that the plans refuse: a patch can still change the fields of its <c>[Voice]</c>.
    /// </summary>
    public static string? VoiceLockReason(EditSession session, Voice voice)
    {
        if (session.ReadOnlyReason is { } locked)
            return locked;
        if (voice.Origin != ValueOrigin.ActiveMod)
            return LowerVoiceText(voice, "rename it, remove it or add comm lines to");
        return session.ActiveMod is { } active ? OwnFileProblem(session, active, voice) : "The profile has no active mod.";
    }

    /// <summary>
    /// Why the active mod cannot change, rename or delete a comm line, or null. The comm line page shows a line with a
    /// reason read-only. The reason is the first refusal that the plans of a line give: the profile is read-only or has
    /// no active mod, the voice is a voice of the base game or of a lower mod, or the line is not in a section of the
    /// voices file of the mod that the editor can change.
    /// </summary>
    public static string? LineLockReason(EditSession session, Voice voice, VoiceLine line)
    {
        var plan = new VoicePlan("");
        return ActiveModOf(session, plan) is { } active && !RefuseLowerLine(plan, voice, line, "stays as it is") &&
               !RefuseLineFile(session, plan, active, voice, line)
            ? null
            : plan.Refusals[0].Message;
    }

    /// <summary>The voice of W with a nickname, or null after a refusal of the plan: W has no such voice, the voice is
    /// not a voice of the active mod, or it is not in the voices file of the mod (see <see cref="OwnFileProblem"/>).</summary>
    /// <param name="verb">The edit in the message, for example "rename" or "remove".</param>
    private static Voice? OwnVoice(EditSession session, VoicePlan plan, Mod active, string nickname, string verb)
    {
        if (session.Voices.Find(nickname.Trim()) is not { } found)
            plan.Refuse("", $"The game data has no voice {nickname.Trim()}.", detail: MissionErrors.ItemNotFound);
        else if (RefuseLowerVoice(plan, found, verb))
            return null;
        else if (OwnFileProblem(session, active, found) is { } fileProblem)
            plan.Refuse(found.Section.Path, fileProblem, found.Section, NotOwnFile);
        else
            return found;
        return null;
    }

    /// <summary>True after a refusal of the plan for a comm line of a voice of the base game or of a lower mod.</summary>
    /// <param name="stays">What the line does in the message, for example "keeps its name" or "stays".</param>
    private static bool RefuseLowerLine(VoicePlan plan, Voice voice, VoiceLine line, string stays)
    {
        if (voice.Origin == ValueOrigin.ActiveMod)
            return false;
        plan.Refuse(line.Section.Path, LowerLineText(voice, stays), line.Section, BaseGameLine);
        return true;
    }

    /// <summary>The first free line name <c>&lt;voice&gt;_&lt;nn&gt;</c> of a voice, with two digits or more.</summary>
    private static string FreeLineName(Voice voice)
    {
        for (var n = 1; ; n++)
        {
            var name = $"{voice.Nickname}_{n.ToString("00", CultureInfo.InvariantCulture)}";
            if (voice.Line(name) == null)
                return name;
        }
    }

    /// <summary>The active mod, or null after a refusal of the plan: the session is read-only, or it has no active
    /// mod.</summary>
    private static Mod? ActiveModOf(EditSession session, VoicePlan plan)
    {
        if (session.ReadOnlyReason is { } locked)
            plan.Refuse("", locked);
        else if (session.ActiveMod is not { } active)
            plan.Refuse("", "The profile has no active mod.");
        else
            return active;
        return null;
    }

    /// <summary>True after a refusal of the plan for a volume, a transcript or a source that the line or the sound
    /// cannot have.</summary>
    /// <param name="what">The word of the item in the message: <see cref="LineWord"/> or <see cref="SoundWord"/>.</param>
    private static bool EntryProblem(VoicePlan plan, string what, string? transcript, LineSource source, int attenuation)
    {
        if (attenuation is < MinAttenuation or > 0)
        {
            plan.Refuse("", $"The volume of a {what} is a whole number from {MinAttenuation} to 0 dB. The game plays the " +
                            $"{what} at this volume.", detail: MissionErrors.FieldValue);
        }
        else if (transcript?.Trim().Length > AudioLines.MaxTranscriptLength)
        {
            plan.Refuse("", "A transcript has at most 1,000 characters.", detail: MissionErrors.FieldValue);
        }
        else if (source.SpeechService is { } service && string.IsNullOrWhiteSpace(service))
        {
            plan.Refuse("", "Give the name of the speech service that made the audio.", detail: SpeechServiceMissing);
        }
        else if (source.SpeechService is { } named &&
                 (named.Trim().Length > LineSource.MaxServiceLength || named.Any(char.IsControl)))
        {
            plan.Refuse("", $"The name of a speech service has at most {LineSource.MaxServiceLength} characters and no " +
                            "control characters.", detail: MissionErrors.FieldValue);
        }
        else
            return false;
        return true;
    }

    /// <summary>A transcript without spaces at its ends, or null for an empty text.</summary>
    private static string? Transcript(string? text) => text?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    /// <summary>Why the plans cannot change the lines of a voice of the active mod, or null. The voice must be in the
    /// voices file of the mod, and the file must be a whole file that the editor can change.</summary>
    private static string? OwnFileProblem(EditSession session, Mod active, Voice voice)
    {
        var own = ContentPaths.VoicesFile(active.Id);
        if (!VfsPath.Comparer.Equals(voice.Section.Path, own))
        {
            return $"The voice {voice.Nickname} is in {voice.Section.Path}. The editor changes the lines of a voice of the " +
                   $"mod only in {own}.";
        }
        return session.OpenDocument(own) is { IsWholeFile: true } document
            ? document.ReadOnlyReason is { } locked ? $"{SceneSections.FileName(own)}: {locked}" : null
            : $"The editor changes the lines of a voice only in a whole file of the active mod, and {own} is not one.";
    }

    /// <summary>
    /// The commands that add a section at the end of the voices file or the sounds file of the active mod, or null after
    /// a refusal of the plan. Without the file, the first command makes it. A file that no <c>[Data]</c> line of the
    /// role names gets its line from a second command.
    /// </summary>
    /// <param name="newFiles">Gets the path when the commands make the file.</param>
    /// <param name="changedFiles">Gets <c>EXE\freelancer.ini</c> when the commands add the <c>[Data]</c> line.</param>
    private static List<EditCommand>? AddToOwnFile(EditSession session, VoicePlan plan, Mod active, string path,
        string role, string type, IReadOnlyList<EntryView> entries, List<string> newFiles, List<string> changedFiles)
    {
        var document = session.OpenDocument(path);
        var exists = document is { State.Exists: true };
        if (exists && document!.ReadOnlyReason is { } locked)
        {
            plan.Refuse(path, $"{SceneSections.FileName(path)}: {locked}");
            return null;
        }
        if (!exists && EditSession.WholeIniFileInRepo(active, path) is { } inRepo)
        {
            plan.Refuse(path, inRepo);
            return null;
        }
        var commands = new List<EditCommand>
        {
            exists ? EditCommand.AddSection(path, type, entries) : EditCommand.NewFile(path, [new SectionEntries(type, entries)]),
        };
        if (!exists)
            newFiles.Add(path);
        if (!session.InRole(role, path))
        {
            if (session.DataLines?.Refusal is { } refusal)
            {
                plan.Refuse(ModOverlay.FreelancerIniPath, refusal.Message, detail: refusal.Detail);
                return null;
            }
            commands.Add(FreelancerIniData.AddLine(role, ContentPaths.DataValue(path)!));
            changedFiles.Add(ModOverlay.FreelancerIniPath);
        }
        return commands;
    }

    /// <summary>The place of a new line of a voice in its file, and the section of the new line. The line goes after
    /// the last line of the voice: before the next <c>[Voice]</c>, or at the end of the file.</summary>
    private static (int Place, SectionRef Sound) SoundPlace(EditSession session, Voice voice, IReadOnlyList<EntryView> entries)
    {
        var path = voice.Section.Path;
        var place = BlockEnd(session.Sections(path), voice.Section);
        var sections = session.WorkingSections(path)!.ToList();
        sections.Insert(place, SectionEdits.Build(SoundType, entries));
        return (place, new SectionRef(path, SectionIdentity.Of(sections, place)));
    }

    /// <summary>The index of the first <c>[Voice]</c> after a <c>[Voice]</c> in the sections of its file, or the count
    /// of the sections when no <c>[Voice]</c> follows. The game files each <c>[Sound]</c> between them under the first
    /// <c>[Voice]</c>.</summary>
    private static int BlockEnd(IReadOnlyList<SectionRef> all, SectionRef voice)
    {
        var after = false;
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Equals(voice))
                after = true;
            else if (after && all[i].Id.Type.Equals(VoiceType, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return all.Count;
    }

    /// <summary>
    /// The command that gives the bank of a voice the leaf of a line with new audio, or null after a refusal of the
    /// plan. A leaf with the hash of the line takes the audio. Without a leaf, the leaf goes at the end. Without a bank,
    /// the command makes it.
    /// </summary>
    /// <param name="leaves">The leaves of the bank in W (see <see cref="ReadBank"/>). The method changes the list.</param>
    /// <param name="old">The bytes of the bank in W, or null without a bank.</param>
    private static EditCommand? BankCommand(IVoiceBankCodec banks, VoicePlan plan, Mod active, Voice voice,
        List<VoiceBankLeaf> leaves, byte[]? old, string line, byte[] wav, List<string> newFiles, List<string> changedFiles)
    {
        var hash = FLHash.CreateID(line);
        var leaf = new VoiceBankLeaf(VoiceBankFormat.LeafName(line), wav);
        var at = leaves.FindIndex(l => VoiceBankFormat.LeafHash(l.Name) == hash);
        if (at < 0)
            leaves.Add(leaf);
        else
            leaves[at] = leaf;
        return WriteBank(banks, plan, active, voice, old, leaves, newFiles, changedFiles);
    }

    /// <summary>
    /// The leaves of the bank of a voice of the active mod, or null after a refusal of the plan: the lower layer has the
    /// bank path, or the bank does not read. The list is empty when the voice has no bank.
    /// </summary>
    /// <param name="old">Gets the bytes of the bank in W, or null without a bank.</param>
    private static List<VoiceBankLeaf>? ReadBank(EditSession session, IVoiceBankCodec banks, VoicePlan plan, Voice voice,
        out byte[]? old)
    {
        old = null;
        var path = VoiceBankFormat.BankPath(voice.Nickname);
        if (session.LowerLayerHas(path))
        {
            plan.Refuse(path, $"The game or a mod has the file {path}, so the voice {voice.Nickname} cannot have its own " +
                              "bank. The game plays the lines of that file. Make a voice with another name.", voice.Section,
                BankTaken);
            return null;
        }
        if (!ReadAsset(session, plan, path, voice.Section, BankUnreadable, out old))
            return null;
        var leaves = new List<VoiceBankLeaf>();
        if (old != null)
        {
            if (banks.Read(old, out var reason) is not { } read)
            {
                plan.Refuse(path, $"The bank {path} does not read: {reason} The game does not play the lines of the voice " +
                                  $"{voice.Nickname}. Correct or delete the bank first.", voice.Section, BankUnreadable);
                return null;
            }
            leaves.AddRange(read);
        }
        return leaves;
    }

    /// <summary>The command that writes the bank of a voice of the active mod with its leaves, or null after a refusal of
    /// the plan. Without a bank in W, the command makes it.</summary>
    /// <param name="old">The bytes of the bank in W, or null without a bank.</param>
    /// <param name="newFiles">Gets the path when the command makes the bank.</param>
    /// <param name="changedFiles">Gets the path when the command changes the bank.</param>
    private static EditCommand? WriteBank(IVoiceBankCodec banks, VoicePlan plan, Mod active, Voice voice, byte[]? old,
        IReadOnlyList<VoiceBankLeaf> leaves, List<string> newFiles, List<string> changedFiles)
    {
        var path = VoiceBankFormat.BankPath(voice.Nickname);
        if (EditSession.AssetInRepo(active) is { } inRepo)
        {
            plan.Refuse(path, inRepo);
            return null;
        }
        if (banks.Write(leaves, out var problem) is not { } bytes)
        {
            plan.Refuse(path, $"The editor cannot write the bank {path}: {problem}", voice.Section);
            return null;
        }
        (old == null ? newFiles : changedFiles).Add(path);
        return old == null ? EditCommand.NewAsset(path, bytes) : EditCommand.SetAsset(path, bytes);
    }

    /// <summary>Reads a binary file of W, or refuses the plan when the file does not read. False after the
    /// refusal.</summary>
    /// <param name="detail">The detail code of the refusal, or null for <see cref="EditPlan.PlanRefused"/>.</param>
    /// <param name="bytes">Gets the bytes of the file, or null when W has no such file.</param>
    private static bool ReadAsset(EditSession session, VoicePlan plan, string path, SectionRef? target, string? detail,
        out byte[]? bytes)
    {
        try
        {
            bytes = session.AssetBytes(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            bytes = null;
            plan.Refuse(path, $"The editor cannot read the file {path}: {e.Message}", target, detail);
            return false;
        }
    }

    /// <summary>The command that writes <c>audio\lines.json</c> with a change, or null after a refusal of the plan,
    /// when the file does not read.</summary>
    private static EditCommand? LinesCommand(EditSession session, VoicePlan plan, Func<AudioLines, AudioLines> change) =>
        ReadLines(session, plan) is { } lines
            ? EditCommand.SetModFile(ModFileDocument.AudioLinesPath, change(lines).ToText())
            : null;

    /// <summary>
    /// Adds the command that writes <c>audio\lines.json</c> with a change of its entries, when an entry changes. A file
    /// without entries goes, as before the first line or sound of the mod. False after a refusal of the plan, when the
    /// file does not read.
    /// </summary>
    private static bool ChangeEntries(EditSession session, VoicePlan plan, Func<AudioLines, AudioLines> change,
        List<EditCommand> commands)
    {
        if (ReadLines(session, plan) is not { } lines)
            return false;
        var changed = change(lines);
        if (!changed.Lines.SequenceEqual(lines.Lines) || !changed.Sounds.SequenceEqual(lines.Sounds))
            commands.Add(EditCommand.SetModFile(ModFileDocument.AudioLinesPath, changed.IsEmpty ? null : changed.ToText()));
        return true;
    }

    /// <summary>The entries of <c>audio\lines.json</c> of the active mod, or null after a refusal of the plan, when the
    /// file does not read. <see cref="AudioLines.Empty"/> without the file.</summary>
    private static AudioLines? ReadLines(EditSession session, VoicePlan plan)
    {
        string? text;
        try
        {
            text = session.ModFileText(ModFileDocument.AudioLinesPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            plan.Refuse("", $"The editor cannot read {ModFileDocument.AudioLinesPath} of the active mod: {e.Message}");
            return null;
        }
        var lines = AudioLines.Parse(text, out var problem);
        if (lines == null)
            plan.Refuse("", problem!);
        return lines;
    }

    /// <summary>The lines of a new section of a text file from their text, as the merge reads a patch line.</summary>
    private static List<EntryView>? Entries(IEnumerable<(string Name, string Text)> lines, out string? error) =>
        ScenePlans.Entries(lines, binary: false, out error);
}
