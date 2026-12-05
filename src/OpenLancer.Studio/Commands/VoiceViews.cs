using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Agent;

namespace OpenLancer.Studio.Commands;

/// <summary>A comm line of a voice under the row of its voice in the Database.</summary>
/// <param name="Section">The <c>[Sound]</c> of the line.</param>
/// <param name="HasAudio">True when the game finds audio for the line (see <see cref="VoiceIndex.Playable"/>).</param>
internal sealed record VoiceLineRef(string Name, SectionRef Section, bool HasAudio);

/// <summary>A row of the Database category "Voices": one voice of W.</summary>
/// <param name="Section">The <c>[Voice]</c> that defines the voice.</param>
/// <param name="Mod">The mod of a voice of a mod, else null.</param>
/// <param name="Unsaved">True when a section of the voice or its bank has an edit that the session did not save.</param>
/// <param name="Face">The face in the comm window as a plain word (see <see cref="VoiceViews.FaceText"/>).</param>
/// <param name="Lines">The comm lines that the game keeps, in load order.</param>
internal sealed record VoiceRowView(string Nickname, SectionRef Section, ValueOrigin Origin, string? Mod, bool Unsaved,
    string Face, IReadOnlyList<VoiceLineRef> Lines)
{
    /// <summary>The number of comm lines for which the game finds no audio.</summary>
    public int LinesWithoutAudio => Lines.Count(l => !l.HasAudio);
}

/// <summary>A comm line on the voice page.</summary>
/// <param name="Section">The <c>[Sound]</c> of the line.</param>
/// <param name="Attenuation">The volume of the line in dB, or null without a whole number.</param>
/// <param name="Audio">The audio of the line, as the game finds it.</param>
/// <param name="Transcript">What the line says, from <c>audio\lines.json</c> of the active mod, or null.</param>
/// <param name="Wav">The WAV bytes of the line as W has them, or null without audio that the game can play.</param>
internal sealed record VoiceLineView(string Name, SectionRef Section, int? Attenuation, LineAudioState Audio,
    string? Transcript, byte[]? Wav);

/// <summary>A face of the comm window that the voice page offers: its label and the <c>script</c> lines that it
/// writes.</summary>
internal sealed record VoiceFaceChoice(string Label, IReadOnlyList<string> Scripts);

/// <summary>The facts of the voice page of a <c>[Voice]</c> that defines a voice.</summary>
/// <param name="File">The install path of the voices file of the <c>[Voice]</c>.</param>
/// <param name="LockReason">Why the active mod cannot change the voice, or null (see
/// <see cref="VoicePlans.VoiceLockReason"/>).</param>
/// <param name="Face">The face of the voice now. Its label is "Other animation" when no choice has its
/// lines.</param>
/// <param name="FaceChoices">The faces that the voice can get: male, female, no face, and the face of each voice with
/// other <c>script</c> lines.</param>
/// <param name="Scripts">The <c>script</c> values of the <c>[Voice]</c>.</param>
/// <param name="Bank">The install path of the bank, or null when the nickname cannot be part of a path.</param>
/// <param name="IniUsers">The lines of the INI files that name the voice.</param>
/// <param name="MissionUsers">The lines of the mission scripts that name the voice.</param>
/// <param name="Completeness">The three parts of a voice that the game needs.</param>
internal sealed record VoicePageView(string Nickname, SectionRef Section, string File, ValueOrigin Origin, string? Mod,
    string? LockReason, VoiceFaceChoice Face, IReadOnlyList<VoiceFaceChoice> FaceChoices, IReadOnlyList<string> Scripts,
    string? Bank, VoiceBankState BankState, IReadOnlyList<VoiceLineView> Lines, IReadOnlyList<ListReference> IniUsers,
    IReadOnlyList<MissionNameUse> MissionUsers, CompletenessReport Completeness)
{
    /// <summary>True when the active mod can change the voice and add lines to it.</summary>
    public bool CanEdit => LockReason == null;
}

/// <summary>
/// The read side of the door of the editor to the voices (content phase C9): the rows of the Database category
/// "Voices" and the facts of the voice page, from the voice index of W (see <see cref="VoiceIndex"/>). So the pages show
/// each edit before the save. The edits go through <see cref="VoiceCommands"/>.
/// </summary>
internal static class VoiceViews
{
    /// <summary>The subject of the fix "Import audio..." of a step of the completeness panel.</summary>
    public const string ImportFix = "import";

    /// <summary>The title of the completeness panel.</summary>
    public const string CompletenessTitle = "Voice";

    /// <summary>The name of the step of the <c>[Voice]</c> section.</summary>
    public const string SectionStep = "Voice section";

    /// <summary>The name of the step of the bank.</summary>
    public const string BankStep = "Audio file";

    /// <summary>The name of the step of the comm lines.</summary>
    public const string LinesStep = "Lines with audio";

    /// <summary>The label of a face whose <c>script</c> lines no choice has.</summary>
    public const string OtherFace = "Other animation";

    /// <summary>The most line names that the detail of the lines step gives.</summary>
    private const int DetailNames = 3;

    /// <summary>The rows of the Database category "Voices": each voice of W, in load order.</summary>
    public static IReadOnlyList<VoiceRowView> Rows(EditSession session)
    {
        var voices = session.Voices;
        return voices.Voices.Select(v => new VoiceRowView(v.Nickname, v.Section, v.Origin, v.ModId,
                IsUnsaved(session, v), FaceText(v.Face),
                v.Lines.Select(l => new VoiceLineRef(l.Name, l.Section, voices.Playable(v, l))).ToList()))
            .ToList();
    }

    /// <summary>
    /// The row of a section in the Database category "Voices": the <c>[Voice]</c> that defines the voice, and the
    /// <c>[Sound]</c> of a comm line row under the row of its voice. Null for a section without a row, for example an
    /// <c>extend</c> section or a line that the game drops. It reads no bank.
    /// </summary>
    public static (SectionRef Voice, SectionRef? Line)? RowOf(EditSession session, SectionRef section)
    {
        var voices = session.Voices;
        if (voices.DefinedAt(section) is { } voice && voice.Section.Equals(section))
            return (voice.Section, null);
        return voices.LineAt(section) is ({ } owner, { } line) ? (owner.Section, line.Section) : null;
    }

    /// <summary>The number of voices of W. It reads no bank.</summary>
    public static int Count(EditSession session) => session.Voices.Voices.Count;

    /// <summary>The face of a voice as a plain word for the Database: "Male", "Female", "No face" or "Other".</summary>
    internal static string FaceText(VoiceFace face) => face switch
    {
        VoiceFace.Male => "Male",
        VoiceFace.Female => "Female",
        VoiceFace.None => "No face",
        _ => "Other",
    };

    /// <summary>True for a <c>[Voice]</c> of a voices file that a <c>voices</c> line of <c>freelancer.ini</c> names. Such a
    /// section has the voice page.</summary>
    public static bool IsVoiceSection(EditSession session, SectionRef section) =>
        section.Id.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase) && session.IsVoicesFile(section.Path);

    /// <summary>
    /// Why a <c>[Voice]</c> of a voices file has no voice page, or null when it defines a voice. The page then shows
    /// only the keys of the section with this note.
    /// </summary>
    /// <param name="voice">The <c>[Voice]</c> that defines the voice that an <c>extend</c> section adds lines to, or
    /// null.</param>
    public static string? NoPageReason(EditSession session, SectionRef section, out SectionRef? voice)
    {
        voice = null;
        var index = session.Voices;
        if (index.DefinedAt(section) != null)
            return null;
        if (index.Drops.FirstOrDefault(d => d.Section.Equals(section)) is { } drop)
        {
            return drop.Kind switch
            {
                VoiceDropKind.RepeatedVoice => $"An earlier [Voice] has the nickname {drop.Name}. The game keeps only " +
                                               "the first voice of a name and drops the lines of this section.",
                VoiceDropKind.UnknownExtend => "No earlier voice has the name of the extend line. The game drops the " +
                                               "lines of this section.",
                _ => "This [Voice] has no nickname and no extend line. The game finds no voice for its lines.",
            };
        }
        var extended = index.Voices.FirstOrDefault(v => v.Extends.Contains(section));
        voice = extended?.Section;
        return extended == null
            ? "The game finds no voice for this section."
            : $"This section adds comm lines to the voice {extended.Nickname}. The page of the voice shows them.";
    }

    /// <summary>The facts of the voice page of a <c>[Voice]</c>, or null when the section defines no voice (see
    /// <see cref="NoPageReason"/>). The view reads the bank and the mission scripts, so make it once for each change
    /// of W.</summary>
    public static VoicePageView? Page(EditSession session, SectionRef section)
    {
        var index = session.Voices;
        if (index.DefinedAt(section) is not { } voice)
            return null;
        var entries = VoiceTools.EntriesOf(session);
        var audio = new VoiceTools.AudioOfLines(session, voice);
        var lines = voice.Lines.Select(l =>
        {
            var found = audio.Of(l);
            return new VoiceLineView(l.Name, l.Section, l.Attenuation, found.State,
                entries.Find(voice.Nickname, l.Name)?.Transcript, found.Wav);
        }).ToList();
        var scripts = ScriptsOf(session, voice);
        var choices = FaceChoices(session, voice);
        var face = choices.FirstOrDefault(c => c.Scripts.SequenceEqual(scripts, StringComparer.OrdinalIgnoreCase)) ??
                   new VoiceFaceChoice(voice.Face == VoiceFace.Other ? OtherFace : FaceText(voice.Face), scripts);
        var bankState = VoiceTools.StateOf(voice.Bank);
        var (iniUsers, missionUsers) = UsersOf(session, voice.Nickname);
        return new VoicePageView(voice.Nickname, voice.Section, session.StoredPath(voice.Section.Path), voice.Origin,
            voice.ModId, VoicePlans.VoiceLockReason(session, voice), face, choices, scripts, voice.BankPath, bankState,
            lines, iniUsers, missionUsers, Completeness(session, voice, bankState, lines));
    }

    /// <summary>The lines that name a voice: the lines of the INI files, for example the voice of a pilot or of a bar
    /// character, and the lines of the mission scripts, for example the voice of an NPC or of a comm line.</summary>
    internal static (IReadOnlyList<ListReference> Ini, IReadOnlyList<MissionNameUse> Missions) UsersOf(
        EditSession session, string voice) =>
        (session.Lists.ReferencesTo("voice", voice),
            session.Missions.References.Uses(MissionReferences.VoiceKinds, voice));

    /// <summary>The <c>script</c> values of the <c>[Voice]</c> that defines a voice.</summary>
    internal static IReadOnlyList<string> ScriptsOf(EditSession session, Voice voice) =>
        session.Get(voice.Section)?.Lines("script").Where(l => l.Values.Count > 0)
            .Select(l => l.Values[0].ToString()?.Trim() ?? "").Where(v => v.Length > 0).ToList() ?? [];

    /// <summary>True when a section of the voice or its bank has an edit that the session did not save. A file without
    /// such an edit has no such section, so the test of its file comes first: a voice of a file that the session did
    /// not change costs one test for each section.</summary>
    internal static bool IsUnsaved(EditSession session, Voice voice)
    {
        bool Unsaved(SectionRef section) => session.HasUnsavedEdits(section.Path) && session.IsUnsaved(section);
        return Unsaved(voice.Section) || voice.Extends.Any(Unsaved) || voice.Lines.Any(l => Unsaved(l.Section)) ||
               voice.Bank is { Unsaved: true };
    }

    /// <summary>
    /// The faces that a voice can get: male, female and no face, as a new voice gets them, then the face of the first
    /// voice of each other set of <c>script</c> lines, in load order. The voice itself does not count.
    /// </summary>
    private static IReadOnlyList<VoiceFaceChoice> FaceChoices(EditSession session, Voice voice)
    {
        List<VoiceFaceChoice> choices =
        [
            new("Male", VoicePlans.MaleScripts),
            new("Female", VoicePlans.FemaleScripts),
            new("No face", []),
        ];
        foreach (var other in session.Voices.Voices.Where(v => v.Face == VoiceFace.Other && v != voice))
        {
            var scripts = ScriptsOf(session, other);
            if (!choices.Any(c => c.Scripts.SequenceEqual(scripts, StringComparer.OrdinalIgnoreCase)))
                choices.Add(new VoiceFaceChoice($"Same as {other.Nickname}", scripts));
        }
        return choices;
    }

    /// <summary>The three parts of a voice that the game needs: the <c>[Voice]</c> without an error, the bank, and comm
    /// lines with audio. A missing part of a voice of the base game is hidden, because the base game misses it too. A
    /// missing part of a voice of a lower mod names that mod and has no fix, because the active mod cannot add it.
    /// </summary>
    private static CompletenessReport Completeness(EditSession session, Voice voice, VoiceBankState bank,
        IReadOnlyList<VoiceLineView> lines)
    {
        var missing = voice.Origin == ValueOrigin.Base ? CompletenessState.Hidden : CompletenessState.Missing;
        var owner = voice.Origin == ValueOrigin.ActiveMod ? null : VoicePlans.OwnerOf(voice.Origin, voice.ModId);
        var sections = voice.Extends.Prepend(voice.Section).ToHashSet();
        var error = VoiceChecks.ProblemsOf(session, voice)
            .FirstOrDefault(p => p.Severity == DiagnosticSeverity.Error && p.Target is { } target &&
                                 sections.Contains(target));
        const string sectionReason = "The game reads the voice and its comm lines from its [Voice] section.";
        var sectionStep = error == null
            ? new CompletenessStep(SectionStep, CompletenessState.Done, sectionReason)
            : new CompletenessStep(SectionStep, missing, sectionReason, error.Message, error.Target, IsError: true);

        var bankPath = voice.BankPath ?? "";
        var bankReason = $"The game reads the audio of each comm line of the voice from its bank {bankPath}.";
        var loose = bank == VoiceBankState.Missing && lines.Count > 0 &&
                    lines.All(l => l.Audio == LineAudioState.LooseFile);
        var bankStep = bank switch
        {
            VoiceBankState.Ok or VoiceBankState.Unsaved => new CompletenessStep(BankStep, CompletenessState.Done,
                bankReason),
            VoiceBankState.Missing when loose => new CompletenessStep(BankStep, CompletenessState.Done,
                "The voice has no bank, so the game plays the loose file of each comm line."),
            VoiceBankState.Missing when owner != null => new CompletenessStep(BankStep, missing, bankReason,
                $"The voice has no bank. It is a voice of {owner}, so the active mod cannot make its bank."),
            VoiceBankState.Missing => new CompletenessStep(BankStep, missing, bankReason,
                "The voice has no bank yet. Import audio for a comm line to make it.", Fix: ImportFix),
            // The page of the voice shows already, so the step has no target. The bank is a file, not a section.
            _ => new CompletenessStep(BankStep, missing, bankReason,
                UnreadableDetail(voice.Bank?.Problem, owner), IsError: true),
        };

        const string linesReason = "The game plays the audio of a comm line when a mission sends it. A line without " +
                                   "audio is silent.";
        var silent = lines.Where(l => l.Audio is LineAudioState.Missing or LineAudioState.Unreadable).ToList();
        var linesStep = lines.Count == 0
            ? owner != null
                ? new CompletenessStep(LinesStep, missing, linesReason,
                    $"The voice has no comm lines. It is a voice of {owner}, so the active mod cannot add lines to it.")
                : new CompletenessStep(LinesStep, missing, linesReason,
                    "The voice has no comm lines. Import audio to add one.", Fix: ImportFix)
            : silent.Count == 0
                ? new CompletenessStep(LinesStep, CompletenessState.Done, linesReason)
                : new CompletenessStep(LinesStep, missing, linesReason, SilentDetail(silent, lines.Count),
                    silent[0].Section);
        return new CompletenessReport(CompletenessTitle, [sectionStep, bankStep, linesStep]);
    }

    /// <summary>The detail of the bank step of a bank that the game cannot read: the problem and what to do. An import
    /// does not replace such a bank, so the step has no fix.</summary>
    /// <param name="owner">The layer of a voice of the base game or of a lower mod, or null for a voice of the active
    /// mod.</param>
    private static string UnreadableDetail(string? problem, string? owner)
    {
        var text = problem is { Length: > 0 } ? problem.TrimEnd().TrimEnd('.') + "." : "The game cannot read the bank.";
        return owner == null
            ? $"{text} Correct or delete the bank file of the mod."
            : $"{text} The bank is a file of {owner}.";
    }

    /// <summary>The detail of the lines step: how many lines are silent, and the names of the first ones.</summary>
    private static string SilentDetail(IReadOnlyList<VoiceLineView> silent, int total)
    {
        var names = string.Join(", ", silent.Take(DetailNames).Select(l => l.Name));
        var more = silent.Count > DetailNames ? $" and {silent.Count - DetailNames} more" : "";
        return $"{silent.Count} of {total} comm lines have no audio: {names}{more}.";
    }
}
