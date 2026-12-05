using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ImGuiNET;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Inspector page of a sound: a <c>[Sound]</c> of a sounds file that the list of the sounds keeps (section F.1 of
/// the dialogue design). It has the parts of <see cref="AudioItemPage"/>, the volume type, and the cutscenes that play
/// the sound. The volume and the volume type change through the plan of <c>set_fields</c>.
/// </summary>
/// <remarks>The transcript of a sound is read-only on the page, because no agent tool changes it after the sound
/// exists (section 2.2, rule 11 of the content plan). A <c>[Sound]</c> that the list does not keep shows its keys with a
/// note (see <see cref="AudioItemViews.NoPageReason"/>).</remarks>
internal sealed class SoundPage(EditorWindow window, PropertyGrid grid, PlanDialog dialog)
    : AudioItemPage(window, grid, dialog)
{
    internal static readonly HelpText SoundHelp = new("Sound",
        "A sound of a sounds file. A room cutscene plays it through a SOUND entity whose template is the nickname of " +
        "the sound. A mission line can also play it.",
        "The Name row renames the sound, its WAV file and each line and cutscene that names it. The Volume and Volume " +
        "type rows write the attenuation and type lines of the [Sound]. Delete removes the [Sound] and its WAV file.");

    /// <summary>The tooltip of the Transcript row.</summary>
    internal const string SoundTranscriptTip = "What the sound says. The editor and the agent read it. The game does " +
                                               "not show it.";

    /// <summary>Why the Transcript row of a sound is read-only.</summary>
    internal const string TranscriptReadOnly = "The agent writes the transcript of a sound when it makes the sound. " +
                                               "The page cannot change it.";

    /// <summary>The tooltip of the Volume row.</summary>
    internal const string SoundVolumeTip =
        "The volume of the sound in dB, from -30 to 0. 0 plays the audio at its full level. The INI key is attenuation.";

    /// <summary>The tooltip of the Volume type row.</summary>
    internal const string TypeTip = "The volume setting of the game options that the sound uses: Voice or Sound " +
                                    "effect. The INI key is type.";

    /// <summary>The tooltip of a row of the section "Cutscenes".</summary>
    internal const string CutsceneTip = "Open the cutscene in the Cutscene tab and select the SOUND entity.";

    /// <summary>The tooltip of a row of the section "Cutscenes" while the game data does not load.</summary>
    internal const string NoDataTip = "The Cutscene tab opens a cutscene after the game data loads.";

    /// <summary>The choices of the Volume type row: the label and the value of the <c>type</c> line.</summary>
    internal static readonly IReadOnlyList<(string Label, string Type)> TypeChoices =
    [
        ("Voice", AudioItemViews.VoiceType),
        ("Sound effect", AudioItemViews.EffectType),
    ];

    /// <summary>The cutscenes of the sound of the last frame, with the edit view and the revision that they came from.
    /// The list is null while the word index of the cutscenes builds.</summary>
    private (EditSession Session, long Revision, string Sound, IReadOnlyList<SoundCutsceneUse>? Uses)? cutscenes;

    protected override string Key => "Section.Sound";

    protected override ObjectKind Kind => ObjectKinds.OfSection("sound");

    protected override string Noun => "sound";

    protected override HelpText Help => SoundHelp;

    protected override string TranscriptTip => SoundTranscriptTip;

    protected override string VolumeTip => SoundVolumeTip;

    /// <summary>True for a section that has this page: a <c>[Sound]</c> of a sounds file.</summary>
    public static bool Shows(EditSession session, SectionRef section) => AudioItemViews.IsSoundsSound(session, section);

    /// <summary>The value of a <c>type</c> line in plain words. A sound without the line plays as a sound
    /// effect.</summary>
    internal static string TypeText(string? type) => type switch
    {
        null or AudioItemViews.EffectType => "Sound effect",
        AudioItemViews.VoiceType => "Voice",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(type),
    };

    public override void Reset()
    {
        base.Reset();
        cutscenes = null;
    }

    protected override AudioItemPageView? ViewOf(EditSession session, SectionRef section) =>
        AudioItemViews.Sound(session, section);

    protected override string? TranscriptLock(string? locked) => TranscriptReadOnly;

    /// <summary>The Volume type dropdown: a choice writes the <c>type</c> line through the plan of the fields.</summary>
    protected override void AfterVolume(EditorSession session, AudioItemPageView view, string? locked)
    {
        Grid.Help(locked == null ? TypeTip : $"{TypeTip} {locked}");
        Grid.Row("Volume type", () =>
        {
            ImGui.BeginDisabled(locked != null);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##type", TypeText(view.Type)))
            {
                foreach (var (label, type) in TypeChoices)
                {
                    var current = type == (view.Type ?? AudioItemViews.EffectType);
                    if (ImGui.Selectable(label, current) && !current)
                    {
                        Window.Commands.Run(VoiceCommands.SetVolumeType(session.Edits, view.Section, type));
                    }
                }

                ImGui.EndCombo();
            }

            ImGui.EndDisabled();
        });
    }

    /// <summary>The section "Cutscenes": a link for each SOUND entity that plays the sound. A click opens the cutscene in
    /// the Cutscene tab.</summary>
    protected override void AfterUsedBy(EditorSession session, AudioItemPageView view)
    {
        var uses = CutscenesOf(session.Edits, view.Name);
        if (uses is { Count: 0 })
        {
            return;
        }

        var title = uses == null ? "Cutscenes" : $"Cutscenes ({uses.Count.ToString(CultureInfo.InvariantCulture)})";
        using (Grid.Bind(null))
        {
            if (!Grid.BeginSection(Key + ".Cutscenes", ObjectKinds.Thn.Script.Icon, title))
            {
                return;
            }

            if (uses == null)
            {
                Grid.NoteRow("The editor reads the cutscenes now.");
            }
            else
            {
                foreach (var use in uses)
                {
                    if (Grid.Link(Path.GetFileName(use.Path), use.Name ?? "SOUND",
                            session.GameData == null ? NoDataTip : CutsceneTip))
                    {
                        Window.ShowInCutscene(use.Path, use.Entity);
                    }
                }
            }

            Grid.EndSection();
        }
    }

    /// <summary>A sound of W plays its bytes, because the game plays the file of the sound.</summary>
    protected override (LinePlaySource Source, Action Play) PlayOf(EditorSession session, AudioItemPageView view)
    {
        var source = view.Audio.State switch
        {
            LineAudioState.Missing or LineAudioState.Unreadable => LinePlaySource.None,
            LineAudioState.Unsaved => LinePlaySource.Staged,
            _ => LinePlaySource.Loaded,
        };
        return (source, () =>
        {
            if (view.Audio.Wav is { } wav)
            {
                Window.Audio.PlayBytes(view.Section, wav, view.Attenuation ?? 0);
            }
        });
    }

    /// <summary>The cutscenes of a sound, made again after each change of the edit view and until the word index is
    /// ready.</summary>
    private IReadOnlyList<SoundCutsceneUse>? CutscenesOf(EditSession edits, string sound)
    {
        if (cutscenes is not { } known || !ReferenceEquals(known.Session, edits) || known.Revision != edits.Revision ||
            known.Sound != sound || known.Uses == null)
        {
            cutscenes = (edits, edits.Revision, sound, AudioItemViews.CutscenesOf(edits, sound));
        }

        return cutscenes.Value.Uses;
    }
}
