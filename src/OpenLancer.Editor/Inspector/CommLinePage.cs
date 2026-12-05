using System;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Inspector page of a comm line: a <c>[Sound]</c> of a voices file that the game keeps as a line of a voice
/// (section F.1 of the dialogue design). It has the parts of <see cref="AudioItemPage"/> and a link to the voice. The
/// transcript and the volume change through the plan of <c>voice_set_line</c>.
/// </summary>
/// <remarks>A <c>[Sound]</c> that the game drops shows its keys with a note (see
/// <see cref="AudioItemViews.NoPageReason"/>).</remarks>
internal sealed class CommLinePage(EditorWindow window, PropertyGrid grid, PlanDialog dialog)
    : AudioItemPage(window, grid, dialog)
{
    internal static readonly HelpText LineHelp = new("Comm line",
        "A line that a voice says: one [Sound] of a voices file. A mission line sends it with the voice, and the game " +
        "plays its audio from the bank of the voice.",
        "The Name row renames the line, its audio in the bank and each mission line that names it. The Volume row writes " +
        @"the attenuation line of the [Sound]. The Transcript row writes the entry of the line in audio\lines.json. " +
        "Delete removes the [Sound] and its audio.");

    /// <summary>The tooltip of the Transcript row.</summary>
    internal const string LineTranscriptTip =
        "What the line says. The editor and the agent read it. The game does not show it. Leave the field to set it.";

    /// <summary>The tooltip of the Volume row.</summary>
    internal const string LineVolumeTip =
        "The volume of the line in dB, from -30 to 0. 0 plays the audio at its full level. The INI key is attenuation.";

    /// <summary>The tooltip of the Voice row.</summary>
    internal const string VoiceTip = "The voice that says the line. The bank of the voice holds the audio of the line.";

    protected override string Key => "Section.CommLine";

    protected override ObjectKind Kind => ObjectKinds.CommLine;

    protected override string Noun => "comm line";

    protected override HelpText Help => LineHelp;

    protected override string TranscriptTip => LineTranscriptTip;

    protected override string VolumeTip => LineVolumeTip;

    /// <summary>True for a section that has this page: a <c>[Sound]</c> of a voices file.</summary>
    public static bool Shows(EditSession session, SectionRef section) => AudioItemViews.IsVoicesSound(session, section);

    protected override AudioItemPageView? ViewOf(EditSession session, SectionRef section) =>
        AudioItemViews.Line(session, section);

    protected override void AfterName(EditorSession session, AudioItemPageView view)
    {
        Grid.Help(VoiceTip);
        Grid.Reference("Voice", ObjectKinds.Voice, view.Voice, null, view.VoiceSection);
    }

    /// <summary>A line of W that the session did not save plays its bytes, and a saved line plays from the loaded game
    /// data (see <see cref="EditorAudio.SourceOf"/>).</summary>
    protected override (LinePlaySource Source, Action Play) PlayOf(EditorSession session, AudioItemPageView view)
    {
        var audio = Window.Audio;
        var voice = view.Voice!;
        var loaded = !session.IsBusy && EditorAudio.HasLine(session.GameData, voice, view.Name);
        var source = EditorAudio.SourceOf(view.Audio.State, loaded);
        return (source, () =>
        {
            if (source == LinePlaySource.Loaded)
            {
                audio.PlayLoaded(view.Section, session.GameData!, voice, view.Name, view.Attenuation ?? 0);
            }
            else if (view.Audio.Wav is { } wav)
            {
                audio.PlayBytes(view.Section, wav, view.Attenuation ?? 0);
            }
        });
    }
}
