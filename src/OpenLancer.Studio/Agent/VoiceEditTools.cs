using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>The numbers of an audio import, so an agent can judge the take (section E.3 of the dialogue design). The
/// numbers describe the audio that the game plays, except the input values.</summary>
/// <param name="Seconds">The length of the audio, with three decimals.</param>
/// <param name="PeakDb">The highest sample in dB of full scale, with one decimal.</param>
/// <param name="RmsDb">The RMS level of all samples in dB of full scale, with one decimal.</param>
/// <param name="Clipped">True when the input has a run of samples at full scale, or when the import cut samples at full
/// scale.</param>
/// <param name="TrimmedMs">The milliseconds of silence that the trim removed at the start and the end.</param>
/// <param name="InputRate">The sample rate of the input file in Hz.</param>
/// <param name="InputChannels">The channels of the input file: 1 or 2.</param>
internal sealed record ImportedAudioView(double Seconds, double PeakDb, double RmsDb, bool Clipped, int TrimmedMs,
    int InputRate, int InputChannels)
{
    public static ImportedAudioView Of(ImportedAudio audio) => new(Math.Round(audio.Seconds, 3),
        Math.Round(audio.PeakDb, 1), Math.Round(audio.RmsDb, 1), audio.Clipped, audio.TrimmedMs, audio.InputRate,
        audio.InputChannels);
}

/// <summary>The result of <c>voice_create</c>, <c>voice_add_line</c>, <c>voice_set_line</c> and
/// <c>sound_create</c>: the result of the edit, with the references of the voice, the line and the sound, the numbers of
/// the audio import and the files that the call makes or changes. A step of <c>edit_batch</c> gives the result of the
/// edit only.</summary>
internal sealed record VoiceEditResult : EditResult
{
    public VoiceEditResult(EditResult result) : base(result)
    {
    }

    /// <summary>The <c>voice:</c> reference of the voice, or null for a sound.</summary>
    public string? Voice { get; init; }

    /// <summary>The <c>comm:</c> reference of the comm line that the call adds or changes, or null.</summary>
    public string? Line { get; init; }

    /// <summary>The <c>list:sound/</c> reference of the new sound, or null.</summary>
    public string? Sound { get; init; }

    /// <summary>The numbers of the audio that the call imports, or null when the call takes no audio file.</summary>
    public ImportedAudioView? Audio { get; init; }

    /// <summary>The install paths of the files that the call makes: the voices file or the sounds file of the mod, a
    /// bank, or the WAV file of a sound.</summary>
    public IReadOnlyList<string> NewFiles { get; init; } = [];

    /// <summary>The install paths of the files that the call changes as a whole: a bank, or <c>EXE\freelancer.ini</c>
    /// for a new <c>[Data]</c> line.</summary>
    public IReadOnlyList<string> ChangedFiles { get; init; } = [];
}

/// <summary>
/// The edit tools of the voices, the comm lines and the sounds of the active mod (sections E.3, E.5 and E.7 of the
/// dialogue design). They make a voice, add a comm line with audio, change a line and make a sound for a room cutscene.
/// Each call is one Undo step, and each tool can be a step of <c>edit_batch</c>.
/// </summary>
/// <remarks>A tool reads an audio file only through the import folder of the host (see <see cref="AudioFolder"/>).
/// It makes its plan through <see cref="VoiceCommands"/>, as the editor pages do. A preview decodes the file and gives
/// the same result, and changes nothing.</remarks>
internal static class VoiceEditTools
{
    /// <summary>The detail code of a call that imports more seconds of audio than the audio limit of the host (see
    /// <see cref="EditScope.CountAudio"/>). The limit is for the whole call, also in <c>edit_batch</c>.</summary>
    public const string AudioSeconds = "AudioSeconds";

    /// <summary>The faces of a new voice, in the order of the help.</summary>
    public static readonly IReadOnlyList<string> Faces = ["male", "female", "none"];

    private static readonly ToolParam Transcript =
        new TextParam("transcript", false, null, null, AudioLines.MaxTranscriptLength);

    private static readonly ToolParam SpeechService =
        new TextParam("speech_service", false, null, null, LineSource.MaxServiceLength);

    private static readonly ToolParam TrimSilence = new FlagParam("trim_silence", true);

    private static readonly ToolParam Normalize = new FlagParam("normalize", true);

    private static readonly IReadOnlyList<string> Sources = AgentTools.Names<LineSourceKind>();

    /// <summary>The arguments of <c>voice_create</c>.</summary>
    public static readonly ToolInput CreateVoiceInput = EditTools.Input(true,
        new TextParam("nickname", true, null, null, pattern: VoicePlans.VoiceNameForm),
        new TextParam("face", false, Faces, Faces[0]),
        new TextParam("like", false, null, null));

    /// <summary>The arguments of <c>voice_add_line</c>.</summary>
    public static readonly ToolInput AddLineInput = EditTools.Input(true,
        new TextParam("voice", true, null, null),
        new TextParam("line", false, null, null, pattern: VoicePlans.LineNameForm),
        new TextParam("audio_file", true, null, null),
        Transcript,
        new TextParam("source", false, Sources, Sources[0]),
        SpeechService,
        Volume(VoicePlans.DefaultAttenuation),
        TrimSilence,
        Normalize);

    /// <summary>The arguments of <c>voice_set_line</c>. No value has a default, so the call changes only the values
    /// that it gives.</summary>
    public static readonly ToolInput SetLineInput = EditTools.Input(true,
        new TextParam("line", true, null, null),
        new TextParam("audio_file", false, null, null),
        Transcript,
        new TextParam("source", false, Sources, null),
        SpeechService,
        Volume(null),
        TrimSilence,
        Normalize);

    /// <summary>The arguments of <c>sound_create</c>.</summary>
    public static readonly ToolInput CreateSoundInput = EditTools.Input(true,
        new TextParam("nickname", true, null, null, pattern: VoicePlans.LineNameForm),
        new TextParam("audio_file", true, null, null),
        Transcript,
        new TextParam("source", false, Sources, Sources[0]),
        SpeechService,
        new TextParam("kind", false, AgentTools.Names<SoundKind>(), AgentTools.Snake(nameof(SoundKind.Voice))),
        new FlagParam("is_2d", true),
        Volume(VoicePlans.DefaultSoundAttenuation),
        TrimSilence,
        Normalize);

    /// <summary>The error kind and the argument of each refusal of <see cref="VoicePlans.CreateVoice"/>, by the detail
    /// code of the refusal.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> CreateVoiceRefusals = new()
    {
        [MissionErrors.NameInvalid] = (EditErrorKind.InvalidValue, "nickname"),
        [VoicePlans.VoiceTaken] = (EditErrorKind.NameTaken, "nickname"),
        [VoicePlans.BankTaken] = (EditErrorKind.NameTaken, "nickname"),
        [VoicePlans.FaceAndLike] = (EditErrorKind.InvalidArgument, "like"),
        [MissionErrors.ItemNotFound] = (EditErrorKind.NotFound, "like"),
        [FreelancerIniData.FormatTooOld] = (EditErrorKind.Refused, null),
    };

    /// <summary>The error kind and the argument of each refusal of <see cref="VoicePlans.AddLine"/>. The schema
    /// already holds the limits of the volume and the transcript, so a value that the plan refuses is the name of the
    /// speech service. A name of only spaces passes the schema, and the plan refuses it as a missing name.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> AddLineRefusals = new()
    {
        [MissionErrors.ItemNotFound] = (EditErrorKind.NotFound, "voice"),
        [VoicePlans.BaseGameVoice] = (EditErrorKind.Refused, "voice"),
        [VoicePlans.NotOwnFile] = (EditErrorKind.Refused, "voice"),
        [VoicePlans.BankTaken] = (EditErrorKind.Refused, "voice"),
        [VoicePlans.BankUnreadable] = (EditErrorKind.Refused, "voice"),
        [MissionErrors.NameInvalid] = (EditErrorKind.InvalidValue, "line"),
        [VoicePlans.LineTaken] = (EditErrorKind.NameTaken, "line"),
        [VoicePlans.HashTaken] = (EditErrorKind.NameTaken, "line"),
        [MissionErrors.FieldValue] = (EditErrorKind.InvalidValue, "speech_service"),
        [VoicePlans.SpeechServiceMissing] = (EditErrorKind.InvalidArgument, "speech_service"),
    };

    /// <summary>The error kind and the argument of each refusal of <see cref="VoicePlans.SetLine"/>.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> SetLineRefusals = new()
    {
        [MissionErrors.ItemNotFound] = (EditErrorKind.NotFound, "line"),
        [VoicePlans.BaseGameLine] = (EditErrorKind.Refused, "line"),
        [VoicePlans.NotOwnFile] = (EditErrorKind.Refused, "line"),
        [VoicePlans.BankTaken] = (EditErrorKind.Refused, "line"),
        [VoicePlans.BankUnreadable] = (EditErrorKind.Refused, "line"),
        [VoicePlans.NothingToSet] = (EditErrorKind.InvalidArgument, null),
        [MissionErrors.FieldValue] = (EditErrorKind.InvalidValue, "speech_service"),
        [VoicePlans.SpeechServiceMissing] = (EditErrorKind.InvalidArgument, "speech_service"),
    };

    /// <summary>The error kind and the argument of each refusal of <see cref="VoicePlans.CreateSound"/>.</summary>
    private static readonly Dictionary<string, (EditErrorKind Kind, string? Field)> CreateSoundRefusals = new()
    {
        [MissionErrors.NameInvalid] = (EditErrorKind.InvalidValue, "nickname"),
        [VoicePlans.SoundTaken] = (EditErrorKind.NameTaken, "nickname"),
        [FreelancerIniData.FormatTooOld] = (EditErrorKind.Refused, null),
        [MissionErrors.FieldValue] = (EditErrorKind.InvalidValue, "speech_service"),
        [VoicePlans.SpeechServiceMissing] = (EditErrorKind.InvalidArgument, "speech_service"),
    };

    private static WholeParam Volume(int? fallback) =>
        new("volume_db", VoicePlans.MinAttenuation, fallback, maximum: 0);

    /// <summary>
    /// Makes a voice of the active mod with the face of the comm window, or with the face of another voice (see
    /// <see cref="VoicePlans.CreateVoice"/>). The first voice also makes the voices file of the mod and its
    /// <c>[Data] voices</c> line in <c>freelancer.ini</c>.
    /// </summary>
    public static ToolStep CreateVoice(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var like = args.Text("like") is { } text
                ? EditTools.At("like", () => VoiceTools.VoiceOf(session, text, "like")).Nickname
                : null;
            // The face has a default, so only a face that the call gives goes against like.
            var face = args.Has("face") ? Enum.Parse<VoiceFace>(args.Text("face")!, ignoreCase: true) : (VoiceFace?)null;
            var plan = VoiceCommands.CreateVoice(session, args.Text("nickname")!, face, like);
            Run(scope, plan, CreateVoiceRefusals);
            finish = result => Shaped(result, plan);
        }, result => finish(result));
    }

    /// <summary>
    /// Imports an audio file of the import folder and adds it as a comm line to a voice of the active mod (see
    /// <see cref="VoicePlans.AddLine"/>). The line goes after the last line of the voice, and its audio goes into the
    /// bank of the voice.
    /// </summary>
    public static ToolStep AddLine(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var voice = EditTools.At("voice", () => VoiceTools.VoiceOf(session, args.Text("voice")!));
            var source = SourceOf(args);
            var audio = Read(call);
            var plan = EditTools.At("audio_file", () => VoiceCommands.AddLine(session, voice.Nickname,
                args.Text("line"), audio, args.Text("transcript"), source, (int)args.Whole("volume_db")!.Value,
                args.Flag("trim_silence"), args.Flag("normalize"), call.Limits.LineSeconds));
            Run(scope, plan, AddLineRefusals);
            finish = result => Shaped(result, plan);
        }, result => finish(result));
    }

    /// <summary>
    /// Changes the audio, the transcript, the volume or the source of a comm line of the active mod (see
    /// <see cref="VoicePlans.SetLine"/>). The name stays, so the mission lines that name the line stay valid. A call
    /// that changes nothing gives <c>no_change</c> with a note.
    /// </summary>
    public static ToolStep SetLine(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var (voice, line) = LineOf(session, args.Text("line")!);
            var audio = args.Has("audio_file") ? Read(call) : null;
            // The flags change only the import of a new file. Their default value, true, means the same as no flag.
            if (audio == null && new[] { "trim_silence", "normalize" }.FirstOrDefault(f => args.Has(f) && !args.Flag(f))
                    is { } flag)
                throw ToolInput.Bad(flag, AgentTexts.Error("voice_import_flag", ("name", flag)));
            var source = args.Has("speech_service") && !args.Has("source") &&
                         VoiceTools.EntriesOf(session).Find(voice.Nickname, line.Name)?.Source.IsSpeechService == true
                ? new LineSource(args.Text("speech_service"))
                : args.Has("source") || args.Has("speech_service") ? SourceOf(args) : null;
            var plan = EditTools.At("audio_file", () => VoiceCommands.SetLine(session, voice.Nickname, line.Name, audio,
                args.Text("transcript"), (int?)args.Whole("volume_db"), source, args.Flag("trim_silence"),
                args.Flag("normalize"), call.Limits.LineSeconds));
            if (plan.Refusals is [{ Rule: MarketPlans.NoChange } same, ..])
            {
                scope.Report(new EditResult(EditStatus.Applied) { Notes = [same.Message] });
                finish = result => Shaped(result, plan) with
                {
                    Voice = ItemRefs.OfVoice(voice.Nickname), Line = ItemRefs.OfCommLine(voice.Nickname, line.Name),
                };
                return;
            }
            Run(scope, plan, SetLineRefusals);
            finish = result => Shaped(result, plan);
        }, result => finish(result));
    }

    /// <summary>
    /// Imports an audio file of the import folder and makes a sound of the active mod with it, for a room cutscene (see
    /// <see cref="VoicePlans.CreateSound"/>). The first sound also makes the sounds file of the mod and its
    /// <c>[Data] sounds</c> line in <c>freelancer.ini</c>.
    /// </summary>
    public static ToolStep CreateSound(ToolCall call)
    {
        Func<EditResult, EditResult> finish = result => result;
        return EditTools.Apply(call, scope =>
        {
            var session = scope.Session;
            var args = call.Args;
            var source = SourceOf(args);
            var audio = Read(call);
            var kind = Enum.Parse<SoundKind>(args.Text("kind")!, ignoreCase: true);
            var plan = EditTools.At("audio_file", () => VoiceCommands.CreateSound(session, args.Text("nickname")!, audio,
                args.Text("transcript"), source, kind, args.Flag("is_2d"), (int)args.Whole("volume_db")!.Value,
                args.Flag("trim_silence"), args.Flag("normalize"), call.Limits.LineSeconds));
            Run(scope, plan, CreateSoundRefusals);
            finish = result => Shaped(result, plan);
        }, result => finish(result));
    }

    /// <summary>Reads the file of <c>audio_file</c> from the import folder of the host.</summary>
    /// <exception cref="EditException">The errors of <see cref="AudioFolder.Read"/>, with the argument
    /// <c>audio_file</c>.</exception>
    private static AudioSource Read(ToolCall call) =>
        EditTools.At("audio_file", () => call.ReadAudio(call.Args.Text("audio_file")));

    /// <summary>The source of the audio: a recording, or the speech service of <c>speech_service</c>. A recording
    /// takes no service name, and a speech service needs one.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> with the detail
    /// <see cref="VoicePlans.SpeechServiceMissing"/>, or for a service name with the source recorded.</exception>
    private static LineSource SourceOf(ToolArgs args)
    {
        var service = args.Text("speech_service");
        if (args.Text("source") != AgentTools.Snake(nameof(LineSourceKind.SpeechService)))
        {
            return service == null
                ? LineSource.Recorded
                : throw ToolInput.Bad("speech_service", AgentTexts.Error("voice_speech_service_recorded"));
        }
        return service != null
            ? new LineSource(service)
            : throw new EditException(new EditError(EditErrorKind.InvalidArgument, VoicePlans.SpeechServiceMissing,
                AgentTexts.Error("voice_speech_service_missing")) { Field = "speech_service" });
    }

    /// <summary>The voice and the comm line of a <c>comm:</c> reference, or of the <c>sec:</c> reference of the
    /// section of a line that the game keeps.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> for another reference, and
    /// <see cref="EditErrorKind.NotFound"/> with the closest names when the line does not resolve.</exception>
    private static (Voice Voice, VoiceLine Line) LineOf(EditSession session, string text) => EditTools.At("line", () =>
    {
        var reference = ItemRefs.Parse(text);
        if (reference.Kind is ItemRefKind.CommLine or ItemRefKind.Section &&
            session.Voices.LineAt(ItemRefs.ResolveSection(session, reference)) is { } found)
            return found;
        throw ToolInput.Bad("line", AgentTexts.Error("comm_ref", ("name", "line"), ("ref", text)));
    });

    /// <summary>Runs a plan in the scope. A plan that refuses throws its refusal with the error kind and the argument of
    /// its detail code in the table. Then the new audio of the plan counts against the audio limit of the call, so a
    /// refusal of the plan comes first.</summary>
    /// <exception cref="EditException">The refusal of the plan, or <see cref="EditErrorKind.Limit"/>
    /// <see cref="AudioSeconds"/>. The caller cancels the batch, so nothing changes.</exception>
    private static void Run(EditScope scope, VoicePlan plan,
        IReadOnlyDictionary<string, (EditErrorKind Kind, string? Field)> refusals)
    {
        UniverseTools.Run(scope, plan,
            error => refusals.TryGetValue(error.Detail ?? "", out var cause) ? cause : null);
        if (plan.Audio is { } audio)
            scope.CountAudio(audio.Seconds);
    }

    /// <summary>The result of a call with the references, the audio and the files of its plan.</summary>
    private static VoiceEditResult Shaped(EditResult result, VoicePlan plan) => new(result)
    {
        Voice = plan.Voice is { } voice ? ItemRefs.OfVoice(voice) : null,
        Line = plan is { Voice: { } owner, Line: { } line } ? ItemRefs.OfCommLine(owner, line) : null,
        Sound = plan.Sound is { } sound ? ItemRefs.OfSound(sound) : null,
        Audio = plan.Audio is { } audio ? ImportedAudioView.Of(audio) : null,
        NewFiles = plan.NewFiles,
        ChangedFiles = plan.ChangedFiles,
    };
}
