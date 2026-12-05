using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Runtime.Audio;

namespace OpenLancer.Studio.Agent;

/// <summary>The state of the bank of a voice, <c>DATA\AUDIO\&lt;nickname&gt;.utf</c>.</summary>
internal enum VoiceBankState
{
    /// <summary>The game reads the bank, and the session saved it.</summary>
    Ok,

    /// <summary>W has no bank. The game plays the loose file of each line, if it has one.</summary>
    Missing,

    /// <summary>The bank of the active mod has an edit that the session did not save.</summary>
    Unsaved,

    /// <summary>The game cannot read the bank. Each line of the voice is silent.</summary>
    Unreadable,
}

/// <summary>The audio of one comm line, as the game finds it.</summary>
internal enum LineAudioState
{
    /// <summary>The bank has audio for the line that the game can play, and the session saved it.</summary>
    Ok,

    /// <summary>The bank has no audio for the line, or the voice has no bank and the line has no loose file. The line
    /// is silent.</summary>
    Missing,

    /// <summary>The voice has no bank, and the line plays its loose file. The retail games play it, but OpenLancer Play
    /// plays only the bank.</summary>
    LooseFile,

    /// <summary>The audio of the line is not a sound that the game can play, or the game cannot read the bank.</summary>
    Unreadable,

    /// <summary>The audio of the line is in the bank of the active mod, but the session did not save it.</summary>
    Unsaved,
}

/// <summary>How the audio of a comm line was made, from <c>audio\lines.json</c> of the active mod.</summary>
internal enum LineSourceKind
{
    /// <summary>A person recorded the line.</summary>
    Recorded,

    /// <summary>A speech service made the line.</summary>
    SpeechService,
}

/// <summary>A voice (tool <c>list_voices</c>).</summary>
/// <param name="Ref">The <c>voice:</c> reference.</param>
/// <param name="File">The install path of the voices file of the <c>[Voice]</c> that defines the voice.</param>
/// <param name="Face">The animation of the head and the body in the comm window, from the <c>script</c> lines.</param>
/// <param name="Lines">The number of comm lines that the game keeps.</param>
/// <param name="LinesWithoutAudio">The number of comm lines for which the game finds no audio.</param>
/// <param name="Bank">The state of the bank.</param>
internal sealed record VoiceRow(string Ref, string Nickname, string File, ItemOrigin Origin, VoiceFace Face, int Lines,
    int LinesWithoutAudio, VoiceBankState Bank);

/// <summary>A comm line of a voice (tool <c>get_voice</c>).</summary>
/// <param name="Ref">The <c>comm:</c> reference.</param>
/// <param name="Line">The name of the line, the <c>msg</c> value.</param>
/// <param name="Attenuation">The level of the line in dB, or null without a whole number.</param>
/// <param name="Seconds">The length of the audio, or null without audio that OpenLancer can read.</param>
/// <param name="Audio">The audio of the line.</param>
/// <param name="Transcript">What the line says, or null.</param>
/// <param name="Source">How the audio was made, or null when <c>audio\lines.json</c> of the active mod does not
/// tell it.</param>
/// <param name="SpeechService">The speech service and its voice, or null.</param>
/// <param name="UsedBy">The <c>line:</c> references of the mission lines that send the line with this voice or wait
/// for it.</param>
internal sealed record VoiceLineRow(string Ref, string Line, int? Attenuation, double? Seconds, LineAudioState Audio,
    string? Transcript, LineSourceKind? Source, string? SpeechService, IReadOnlyList<string> UsedBy);

/// <summary>A line of an INI file or a mission script that names a voice.</summary>
/// <param name="Ref">The reference of the section of an INI line, or the <c>line:</c> reference of a mission
/// line.</param>
/// <param name="Key">The key of the line.</param>
internal sealed record VoiceUseRow(string Ref, string Key);

/// <summary>A voice with one page of its comm lines (tool <c>get_voice</c>).</summary>
/// <param name="Ref">The <c>voice:</c> reference.</param>
/// <param name="File">The install path of the voices file of the <c>[Voice]</c> that defines the voice.</param>
/// <param name="Extends">The install paths of the voices files with an <c>extend</c> section that adds lines to the
/// voice, in load order.</param>
/// <param name="Scripts">The <c>script</c> values of the <c>[Voice]</c> that defines the voice.</param>
/// <param name="Bank">The install path of the bank, or null when the nickname cannot be part of a path.</param>
/// <param name="BankState">The state of the bank.</param>
/// <param name="Lines">The comm lines of the page, in load order.</param>
/// <param name="Total">The number of comm lines of all pages.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last page.</param>
/// <param name="UsedBy">The first lines that name the voice.</param>
/// <param name="UsedByTotal">The number of lines that name the voice.</param>
/// <param name="Problems">The problems of the voice, its lines and its bank, without the problems that the base game has
/// too (decision D519).</param>
internal sealed record VoiceView(string Ref, string Nickname, string File, ItemOrigin Origin,
    IReadOnlyList<string> Extends, IReadOnlyList<string> Scripts, VoiceFace Face, string? Bank, VoiceBankState BankState,
    IReadOnlyList<VoiceLineRow> Lines, int Total, string? NextCursor, IReadOnlyList<VoiceUseRow> UsedBy, int UsedByTotal,
    IReadOnlyList<Problem> Problems);

/// <summary>
/// The agent read tools of the voices (section E.2 of the dialogue design). They read the voice index of the session
/// (see <see cref="VoiceIndex"/>), the entries of <c>audio\lines.json</c> of the active mod (see
/// <see cref="AudioLines"/>) and the voice checks (see <see cref="VoiceChecks"/>).
/// </summary>
internal static class VoiceTools
{
    /// <summary>
    /// One page of the voices, in load order. The rows of the page read the bank of each voice. The filter
    /// <c>problems_only</c> reads the bank of each voice.
    /// </summary>
    public static ToolStep ListVoices(ToolCall call)
    {
        var session = call.Session;
        var voices = session.Voices;
        var text = call.Args.Text("text");
        var origin = call.Args.Text("origin");
        var problemsOnly = call.Args.Flag("problems_only");
        var rows = voices.Voices
            .Where(v => origin == "all" || origin == "base" == (v.Origin == ValueOrigin.Base))
            .Where(v => ToolCall.Matches(text, v.Nickname))
            .Where(v => !problemsOnly || HasProblems(voices, v))
            .ToList();
        return ToolResult.Of(call.Paged(rows, v => new VoiceRow(ItemRefs.OfVoice(v.Nickname), v.Nickname,
            session.StoredPath(v.Section.Path), OriginOf(session, v), v.Face, v.Lines.Count,
            v.Lines.Count(l => !voices.Playable(v, l)), StateOf(v.Bank))));
    }

    /// <summary>
    /// A voice with its problems, the lines that name it and one page of its comm lines. The session part reads the
    /// bank, the loose files and the mission scripts. The tail decodes the audio of the lines of the page on a thread
    /// of its own (<see cref="OwnThread"/>), because a decode takes time. The tail reads only the bytes that the session
    /// part gives it.
    /// </summary>
    public static ToolStep GetVoice(ToolCall call)
    {
        var session = call.Session;
        var voice = VoiceOf(session, call.Args.Text("voice")!);
        var text = call.Args.Text("text");
        var entries = EntriesOf(session);
        AudioLineEntry? Entry(VoiceLine line) => entries.Find(voice.Nickname, line.Name);
        var lines = voice.Lines.Where(l => ToolCall.Matches(text, l.Name, Entry(l)?.Transcript)).ToList();
        var page = call.Paged(lines, l => l);
        var references = session.Missions.References;
        var lineUsers = references.Uses(MissionReferences.CommLineKinds, page.Rows.Select(l => l.Name),
                references.OfVoice(voice.Nickname))
            .ToLookup(u => FLHash.CreateID(u.Name), MissionLineRef);
        var audio = new AudioOfLines(session, voice);
        var parts = page.Rows
            .Select(l => (Line: l, Entry: Entry(l), Audio: audio.Of(l), UsedBy: lineUsers[l.Hash].ToList()))
            .ToList();
        // A voice of many NPCs has many users, so the view gives the first rows only.
        var users = UsersOf(session, voice);
        var extends = voice.Extends.Select(s => session.StoredPath(s.Path)).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var problems = VoiceChecks.ProblemsOf(session, voice).Select(d => AgentRows.ProblemOf(session, d))
            .Where(p => AgentRows.Shows(p, baseGame: false)).ToList();
        var view = new VoiceView(ItemRefs.OfVoice(voice.Nickname), voice.Nickname, session.StoredPath(voice.Section.Path),
            OriginOf(session, voice), extends, ScriptsOf(session, voice), voice.Face, voice.BankPath, StateOf(voice.Bank),
            [], page.Total, page.NextCursor, users.Take(call.Limits.ListRows).ToList(), users.Count, problems);
        return ToolStep.Then(cancel => OwnThread.Run(() =>
        {
            var result = new List<VoiceLineRow>();
            foreach (var part in parts)
            {
                cancel.ThrowIfCancellationRequested();
                result.Add(Row(voice, part.Line, part.Entry, part.Audio, part.UsedBy));
            }
            return ToolResult.Of(view with { Lines = result });
        }, cancel));
    }

    /// <summary>The voice of an argument: a nickname or a <c>voice:</c> reference.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for another reference, and
    /// <see cref="EditErrorKind.NotFound"/> with the closest names when no voice has the name.</exception>
    internal static Voice VoiceOf(EditSession session, string text, string field = "voice")
    {
        // No nickname holds a ':' (section 5.6 of the MCP1 design), so a text with one is a reference.
        var reference = text.Contains(':') ? ItemRefs.Parse(text) : new ItemReference(ItemRefKind.Voice, text.Trim());
        if (reference.Kind != ItemRefKind.Voice)
            throw ToolInput.Bad(field, AgentTexts.Error("voice_ref", ("name", field), ("ref", text)));
        return ItemRefs.ResolveVoice(session, reference);
    }

    /// <summary>True when the game finds no audio for a comm line of the voice, or cannot read the bank.</summary>
    private static bool HasProblems(VoiceIndex voices, Voice voice) =>
        voice.Bank is { Exists: true, Problem: not null } || voice.Lines.Any(l => !voices.Playable(voice, l));

    private static VoiceBankState StateOf(VoiceBank? bank) =>
        bank is not { Exists: true } ? VoiceBankState.Missing
        : bank.Problem != null ? VoiceBankState.Unreadable
        : bank.Unsaved ? VoiceBankState.Unsaved
        : VoiceBankState.Ok;

    /// <summary>The layer of the <c>[Voice]</c> that defines the voice. The voice is unsaved when a section of it or its
    /// bank has an edit that the session did not save.</summary>
    private static ItemOrigin OriginOf(EditSession session, Voice voice) =>
        new(voice.Origin, voice.ModId,
            session.IsUnsaved(voice.Section) || voice.Extends.Any(session.IsUnsaved) ||
            voice.Lines.Any(l => session.IsUnsaved(l.Section)) || voice.Bank is { Unsaved: true });

    private static IReadOnlyList<string> ScriptsOf(EditSession session, Voice voice) =>
        session.Get(voice.Section)?.Lines("script").Where(l => l.Values.Count > 0)
            .Select(l => l.Values[0].ToString()?.Trim() ?? "").Where(v => v.Length > 0).ToList() ?? [];

    /// <summary>The entries of <c>audio\lines.json</c> of the active mod. Empty without an active mod, and when the file
    /// does not read. The save gate reports a file that does not read.</summary>
    internal static AudioLines EntriesOf(EditSession session)
    {
        try
        {
            return AudioLines.Parse(session.ModFileText(ModFileDocument.AudioLinesPath), out _) ?? AudioLines.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AudioLines.Empty;
        }
    }

    /// <summary>The lines that name the voice: the lines of the INI files first, then the lines of the mission scripts,
    /// for example the voice of an NPC or of a comm line.</summary>
    private static List<VoiceUseRow> UsersOf(EditSession session, Voice voice) =>
    [
        .. session.Lists.ReferencesTo("voice", voice.Nickname)
            .Select(r => new VoiceUseRow(ItemRefs.Canonical(session, r.Section), r.Key)),
        .. session.Missions.References.Uses(MissionReferences.VoiceKinds, voice.Nickname)
            .Select(u => new VoiceUseRow(MissionLineRef(u), u.Key)),
    ];

    private static string MissionLineRef(MissionNameUse use) =>
        new RowRef(new ItemRef(use.Section.Path, use.Section.Id), use.Row).Reference;

    /// <summary>The row of a line, with the length of its audio from the engine decoder. Audio that the decoder cannot
    /// read is unreadable.</summary>
    private static VoiceLineRow Row(Voice voice, VoiceLine line, AudioLineEntry? entry, LineAudio audio,
        IReadOnlyList<string> usedBy)
    {
        var (state, seconds) = (audio.State, (double?)null);
        if (audio.Wav is { } wav)
        {
            var facts = AudioImport.Describe(new AudioSource(line.Name + ".wav", wav, ""), out _);
            if (facts == null)
                state = LineAudioState.Unreadable;
            else
                seconds = Math.Round(facts.Seconds, 3);
        }
        return new VoiceLineRow(ItemRefs.OfCommLine(voice.Nickname, line.Name), line.Name, line.Attenuation, seconds, state,
            entry?.Transcript, KindOf(entry?.Source), entry?.Source.SpeechService, usedBy);
    }

    /// <summary>The kind of the source of an entry of <c>audio\lines.json</c>, or null without an entry.</summary>
    internal static LineSourceKind? KindOf(LineSource? source) =>
        source == null ? null : source.IsSpeechService ? LineSourceKind.SpeechService : LineSourceKind.Recorded;

    /// <summary>The audio state of a line, and the WAV bytes for the decoder, or null without audio to decode.</summary>
    internal sealed record LineAudio(LineAudioState State, byte[]? Wav);

    /// <summary>
    /// The audio of the lines of one voice, as the game finds it (see <see cref="VoiceIndex.Playable"/>): the leaf of
    /// the line in the bank, else the loose file of the line when the voice has no bank. It reads the bank once, and the
    /// bank at the last save once when the bank has an edit that the session did not save.
    /// </summary>
    internal sealed class AudioOfLines(EditSession session, Voice voice)
    {
        private readonly Lazy<Dictionary<uint, byte[]>?> leaves = new(() => Leaves(session.AssetBytes, voice.Bank!.Path));

        private readonly Lazy<Dictionary<uint, byte[]>?> savedLeaves =
            new(() => Leaves(session.SavedAssetBytes, voice.Bank!.Path));

        public LineAudio Of(VoiceLine line)
        {
            if (voice.Bank is not { Exists: true } bank)
                return Loose(line);
            if (bank.Problem != null || leaves.Value is not { } all)
                return new LineAudio(LineAudioState.Unreadable, null);
            if (!all.TryGetValue(line.Hash, out var wav))
                return new LineAudio(LineAudioState.Missing, null);
            if (VoiceChecks.WavProblem(wav) != null)
                return new LineAudio(LineAudioState.Unreadable, null);
            // Only a leaf that differs from the bank of the last save is unsaved.
            var unsaved = bank.Unsaved &&
                          (savedLeaves.Value is not { } before || !before.TryGetValue(line.Hash, out var old) ||
                           !old.AsSpan().SequenceEqual(wav));
            return new LineAudio(unsaved ? LineAudioState.Unsaved : LineAudioState.Ok, wav);
        }

        /// <summary>The loose file of a line of a voice without a bank.</summary>
        private LineAudio Loose(VoiceLine line)
        {
            if (line.File is not { } file || session.DataPath(file) is not { } path || !session.HasFile(path))
                return new LineAudio(LineAudioState.Missing, null);
            var wav = Read(session.AssetBytes, path);
            return wav == null || VoiceChecks.WavProblem(wav) != null
                ? new LineAudio(LineAudioState.Unreadable, null)
                : new LineAudio(LineAudioState.LooseFile, wav);
        }

        /// <summary>The WAV bytes of each leaf of a bank by the hash of its line, or null when the bank does not read.
        /// The first leaf of a hash wins.</summary>
        private static Dictionary<uint, byte[]>? Leaves(Func<string, byte[]?> bytes, string path)
        {
            if (Read(bytes, path) is not { } bank)
                return null;
            using var stream = new MemoryStream(bank, false);
            if (VoiceBankFormat.ReadLeaves(stream, out _) is not { } leaves)
                return null;
            var result = new Dictionary<uint, byte[]>();
            foreach (var leaf in leaves)
            {
                if (VoiceBankFormat.LeafHash(leaf.Name) is { } hash)
                    result.TryAdd(hash, leaf.Wav);
            }
            return result;
        }

        internal static byte[]? Read(Func<string, byte[]?> bytes, string path)
        {
            try
            {
                return bytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
