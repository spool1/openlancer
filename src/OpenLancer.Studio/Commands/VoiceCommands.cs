using System;
using System.Collections.Generic;
using System.IO;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio.Agent;

namespace OpenLancer.Studio.Commands;

/// <summary>
/// The door of the editor pages and the agent tools to the voices, the comm lines and the sounds of the active mod
/// (content phase C8). A wrapper with audio imports the audio file of the user first (see <see cref="AudioImport"/>).
/// Then it makes the plan of <see cref="VoicePlans"/>, with the bank writer of the engine as the bank codec.
/// </summary>
/// <remarks>
/// <para>An agent tool reads an audio file only through <see cref="AudioFolder"/>. The editor reads a file that the user
/// picks through <see cref="ReadFile"/>. Both give an <see cref="AudioSource"/> with the hash of the bytes.</para>
/// <para>A plan reads W when it is made, so run its command at once.</para>
/// </remarks>
internal static class VoiceCommands
{
    /// <summary>
    /// Reads an audio file at a path on the disk, with the limits of the import. The editor gives the path of a file
    /// that the user picks. <see cref="AudioFolder.Read"/> also calls it for a name that it checked.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="name">The name of the file in messages and in <c>audio\lines.json</c>, or null for the file name of
    /// the path.</param>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidValue"/> <see cref="AudioImport.Unreadable"/>:
    /// the extension is not in <see cref="AudioImport.Extensions"/>, or the file does not open.
    /// <see cref="EditErrorKind.NotFound"/> <see cref="AudioFolder.Missing"/>: no file has the path.
    /// <see cref="EditErrorKind.Limit"/> <see cref="AudioImport.TooLarge"/>: the file is larger than
    /// <see cref="AudioImport.MaxInputBytes"/>.</exception>
    internal static AudioSource ReadFile(string path, string? name = null)
    {
        name ??= Path.GetFileName(path);
        if (AudioImport.ExtensionProblem(name) is { } extension)
            throw new EditException(extension);
        byte[] bytes;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                throw new EditException(new EditError(EditErrorKind.NotFound, AudioFolder.Missing,
                    $"The audio file {name} does not exist. Give the path of an audio file."));
            }
            if (AudioImport.SizeProblem(name, file.Length) is { } before)
                throw new EditException(before);
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw NotOpened(name, e);
        }
        // The file can grow between the two reads.
        if (AudioImport.SizeProblem(name, bytes.LongLength) is { } after)
            throw new EditException(after);
        return AudioSource.Of(name, bytes);
    }

    /// <summary>The error of an audio file that does not open.</summary>
    internal static EditException NotOpened(string name, Exception e) =>
        new(AudioImport.UnreadableError(name, "the file does not open (" + e.Message.TrimEnd('.') + ")"));

    /// <summary>The audio of a line or a sound from an audio file. See <see cref="AudioImport.Import"/>.</summary>
    /// <param name="maxSeconds">The largest length of the audio after the trim. An agent call gives the line limit of
    /// its host (<see cref="AgentLimits.LineSeconds"/>).</param>
    /// <exception cref="EditException">The import refuses the file. The error has the detail code of the
    /// import.</exception>
    internal static ImportedAudio Import(AudioSource audio, bool trimSilence = true, bool normalize = true,
        double maxSeconds = AudioImport.DefaultMaxSeconds) =>
        AudioImport.Import(audio, out var refusal, trimSilence, normalize, maxSeconds) ??
        throw new EditException(refusal!);

    /// <summary>Plans a new voice of the active mod. See <see cref="VoicePlans.CreateVoice"/>.</summary>
    internal static VoicePlan CreateVoice(EditSession session, string nickname, VoiceFace? face = null,
        string? like = null) =>
        VoicePlans.CreateVoice(session, nickname, face, like);

    /// <summary>Imports an audio file and plans a new comm line of a voice of the active mod with it. See
    /// <see cref="VoicePlans.AddLine"/>.</summary>
    /// <exception cref="EditException">The import refuses the file.</exception>
    internal static VoicePlan AddLine(EditSession session, string voice, string? line, AudioSource audio,
        string? transcript, LineSource source, int attenuation = VoicePlans.DefaultAttenuation, bool trimSilence = true,
        bool normalize = true, double maxSeconds = AudioImport.DefaultMaxSeconds) =>
        VoicePlans.AddLine(session, VoiceBankWriter.Instance, voice, line,
            Import(audio, trimSilence, normalize, maxSeconds), transcript, source, attenuation);

    /// <summary>Plans a change of a comm line of a voice of the active mod. New audio comes from an import of the
    /// file. See <see cref="VoicePlans.SetLine"/>.</summary>
    /// <param name="audio">The new audio file, or null to keep the audio.</param>
    /// <exception cref="EditException">The import refuses the file.</exception>
    internal static VoicePlan SetLine(EditSession session, string voice, string line, AudioSource? audio = null,
        string? transcript = null, int? attenuation = null, LineSource? source = null, bool trimSilence = true,
        bool normalize = true, double maxSeconds = AudioImport.DefaultMaxSeconds) =>
        VoicePlans.SetLine(session, VoiceBankWriter.Instance, voice, line,
            audio == null ? null : Import(audio, trimSilence, normalize, maxSeconds), transcript, attenuation, source);

    /// <summary>Imports an audio file and plans a new sound of the active mod with it. See
    /// <see cref="VoicePlans.CreateSound"/>.</summary>
    /// <exception cref="EditException">The import refuses the file.</exception>
    internal static VoicePlan CreateSound(EditSession session, string nickname, AudioSource audio, string? transcript,
        LineSource source, SoundKind kind = SoundKind.Voice, bool is2d = true,
        int attenuation = VoicePlans.DefaultSoundAttenuation, bool trimSilence = true, bool normalize = true,
        double maxSeconds = AudioImport.DefaultMaxSeconds) =>
        VoicePlans.CreateSound(session, nickname, Import(audio, trimSilence, normalize, maxSeconds), transcript, source,
            kind, is2d, attenuation);

    /// <summary>Plans a new name for a voice, a comm line or a sound of the active mod. See
    /// <see cref="VoicePlans.Rename"/>.</summary>
    internal static VoicePlan Rename(EditSession session, VoiceItem item, string newName) =>
        VoicePlans.Rename(session, VoiceBankWriter.Instance, item, newName);

    /// <summary>Plans a new nickname for a voice of the active mod, for the Name row of the voice page. See
    /// <see cref="VoicePlans.Rename"/>.</summary>
    internal static EditPlan RenameVoice(EditSession session, string voice, string newName) =>
        Rename(session, VoiceItem.OfVoice(voice), newName);

    /// <summary>
    /// Plans a new comm line of a voice of the active mod from an audio file that the user picks, for "Import
    /// audio..." of the voice page (section 2.2, rule 11 of the content plan). It reads the file (see
    /// <see cref="ReadFile"/>) and plans the line as <c>voice_add_line</c> does, with the first free name, the recorded
    /// source and no transcript.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <exception cref="EditException">The file does not read, or the import refuses it.</exception>
    internal static EditPlan ImportLine(EditSession session, string voice, string path) =>
        AddLine(session, voice, null, ReadFile(path), null, LineSource.Recorded);

    /// <summary>
    /// Plans the face of a voice in the comm window, for the Face animation row of the voice page: the
    /// <c>script</c> lines of a choice of <see cref="VoicePageView.FaceChoices"/>. The plan of the field edits writes
    /// them, as <c>set_fields</c> does, so the entry adds no new rule.
    /// </summary>
    /// <param name="voice">The <c>[Voice]</c> that defines the voice.</param>
    internal static EditPlan SetFace(EditSession session, SectionRef voice, VoiceFaceChoice face) =>
        FieldCommands.SetLines(session, voice, "script", face.Scripts, $"Set face {face.Label}");

    /// <summary>Plans the delete of voices, comm lines and sounds of the active mod, with their parts. The lines that
    /// name them show "Missing". See <see cref="VoicePlans.Delete"/>.</summary>
    internal static VoicePlan Delete(EditSession session, IReadOnlyList<VoiceItem> targets) =>
        VoicePlans.Delete(session, VoiceBankWriter.Instance, targets);
}
