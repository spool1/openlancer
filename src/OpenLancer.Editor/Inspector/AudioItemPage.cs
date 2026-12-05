using System;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using ImGuiNET;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Editing;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The parts that the Inspector pages of a comm line and of a sound share (section F.1 of the dialogue design). The
/// first section has an info icon. It shows the name, the audio with its state, length, format and level and a Play
/// button, the transcript, the volume and the source, and a Delete button. Then come the lines that name the item. The
/// panel adds the raw INI block. The page reads W, so an agent line or sound shows before the save.
/// </summary>
/// <remarks>
/// <para>The hand edits use the plans of the agent tools, through <see cref="VoiceCommands"/> (section 2.2, rule 11 of
/// the content plan): the name (<c>rename_item</c>), the delete (<c>delete_items</c>), the volume and the transcript of
/// a comm line (<c>voice_set_line</c>), and the fields of a sound (<c>set_fields</c>). A rename or a delete that changes
/// other files or leaves lines with "Missing" asks first in the dialog of the plan.</para>
/// <para>An item of the base game or of a lower mod is read-only, and Play works for it. A patch can still change the
/// volume and the volume type of a sound of a lower layer, as <c>set_fields</c> can.</para>
/// </remarks>
internal abstract class AudioItemPage
{
    /// <summary>The most characters that the Name field takes. The rename plan checks the rules of a name.</summary>
    private const uint MaxName = 64;

    /// <summary>The lowest level of the level bar in dB. A quieter level shows an empty bar.</summary>
    internal const double LevelFloor = -60;

    /// <summary>The tooltip of the Audio row.</summary>
    internal const string AudioTip = "The audio as the game finds it, and the Play button. Play writes nothing.";

    /// <summary>The tooltip of the Length row.</summary>
    internal const string LengthTip = "The length of the audio. A mission trigger that waits for the line waits this long.";

    /// <summary>The tooltip of the Format row.</summary>
    internal const string FormatTip = "The audio format of the file and its sample rate. The audio import makes 22,050 Hz " +
                                      "mono audio.";

    /// <summary>The tooltip of the Level row.</summary>
    internal const string LevelTip = "The bar shows the average (RMS) level of the audio. The text also gives the highest " +
                                     "sample. 0 dB is full scale. The audio import sets new audio to about -18 dB RMS.";

    /// <summary>The tooltip of the Source row.</summary>
    internal const string SourceTip = "How the audio was made, from audio/lines.json of the active mod. Only the editor " +
                                      "reads it.";

    private readonly SchemaPage sectionPage;
    private readonly PlanDialog dialog;
    private readonly PageFieldEdit<string> nameEdit = new();
    private readonly PageFieldEdit<string> transcriptEdit = new();
    private readonly PageFieldEdit<int> volumeEdit = new();
    private Page? page;

    protected AudioItemPage(EditorWindow window, PropertyGrid grid, PlanDialog dialog)
    {
        Window = window;
        Grid = grid;
        this.dialog = dialog;
        sectionPage = new SchemaPage(window, grid);
    }

    protected EditorWindow Window { get; }

    protected PropertyGrid Grid { get; }

    /// <summary>The start of the keys of the sections of the page in the grid.</summary>
    protected abstract string Key { get; }

    /// <summary>The kind of the item, for the icon of the first section.</summary>
    protected abstract ObjectKind Kind { get; }

    /// <summary>The item in the texts of the page, for example "comm line".</summary>
    protected abstract string Noun { get; }

    /// <summary>The title and the text of the info icon of the first section.</summary>
    protected abstract HelpText Help { get; }

    /// <summary>The tooltip of the Transcript row.</summary>
    protected abstract string TranscriptTip { get; }

    /// <summary>The tooltip of the Volume row.</summary>
    protected abstract string VolumeTip { get; }

    /// <summary>The view of the page of a section, with the edit view that it came from and the audio facts.</summary>
    /// <param name="Revision">The revision of the edit view (see <see cref="EditSession.Revision"/>).</param>
    /// <param name="Measured">The facts and the levels of the audio. A thread of its own decodes the audio, so the value
    /// is null until it is known.</param>
    internal sealed record Page(EditSession Session, long Revision, SectionRef Section, AudioItemPageView View,
        StrongBox<ItemAudioView?> Measured);

    /// <summary>The view of the page of a section, or null when the section has no page.</summary>
    protected abstract AudioItemPageView? ViewOf(EditSession session, SectionRef section);

    /// <summary>The rows after the Name row, for example the voice of a comm line.</summary>
    protected virtual void AfterName(EditorSession session, AudioItemPageView view)
    {
    }

    /// <summary>The rows after the Volume row, for example the volume type of a sound.</summary>
    /// <param name="locked">Why the fields of the item cannot change now, or null.</param>
    protected virtual void AfterVolume(EditorSession session, AudioItemPageView view, string? locked)
    {
    }

    /// <summary>Why the Transcript row cannot change the transcript now, or null.</summary>
    /// <param name="locked">Why the fields of the item cannot change now, or null.</param>
    protected virtual string? TranscriptLock(string? locked) => locked;

    /// <summary>The sections after the section "Used by", for example the cutscenes of a sound.</summary>
    protected virtual void AfterUsedBy(EditorSession session, AudioItemPageView view)
    {
    }

    /// <summary>The source of the Play button and the start of the audio.</summary>
    protected abstract (LinePlaySource Source, Action Play) PlayOf(EditorSession session, AudioItemPageView view);

    /// <summary>The format of the audio in plain words, with the sample rate, for example "WAV, 22,050 Hz". An empty
    /// text while the format is not known.</summary>
    internal static string FormatText(string? format, int? sampleRate)
    {
        var name = format switch
        {
            null => null,
            "wav" => "WAV",
            "wav_mp3" => "MP3 in a WAV file",
            "mp3" => "MP3",
            "ogg_vorbis" => "Ogg Vorbis",
            "flac" => "FLAC",
            _ => format.Replace('_', ' ').ToUpperInvariant(),
        };
        var rate = sampleRate is { } hz ? hz.ToString("#,0", CultureInfo.InvariantCulture) + " Hz" : null;
        return name != null && rate != null ? $"{name}, {rate}" : name ?? rate ?? "";
    }

    /// <summary>The part of the level bar for a level in dB: 0 at <see cref="LevelFloor"/> and below, 1 at 0 dB.</summary>
    internal static float LevelFraction(double db) => (float)Math.Clamp((db - LevelFloor) / -LevelFloor, 0, 1);

    /// <summary>The text of the level bar, for example "RMS -18.0 dB, peak -1.0 dB".</summary>
    internal static string LevelText(double rmsDb, double peakDb) =>
        string.Create(CultureInfo.InvariantCulture, $"RMS {rmsDb:0.0} dB, peak {peakDb:0.0} dB");

    /// <summary>The tooltip of the Name row of an item, for example of a "comm line".</summary>
    /// <param name="locked">True when the item cannot change its name.</param>
    internal static string NameTip(string noun, bool locked) => locked
        ? $"The name of the {noun}. Other files name the {noun} with it."
        : $"The name of the {noun}. A new name also changes the other files that name it. Enter sets it.";

    /// <summary>The tooltip of the Transcript row: the text of the row and how to set it, or why it cannot change.</summary>
    /// <param name="locked">Why the transcript cannot change now, or null.</param>
    internal static string TranscriptHelp(string tip, string? locked) =>
        locked == null ? $"{tip} Leave the field to set it." : $"{tip} {locked}";

    /// <summary>The source of the audio in plain words.</summary>
    internal static string SourceText(LineSourceKind? source, string? speechService) => source switch
    {
        LineSourceKind.Recorded => "Recorded",
        LineSourceKind.SpeechService when !string.IsNullOrWhiteSpace(speechService) => $"Speech service ({speechService})",
        LineSourceKind.SpeechService => "Speech service",
        _ => "Not known",
    };

    /// <summary>Forgets the view and the open edits of the fields. Call it when the profile closes.</summary>
    public virtual void Reset()
    {
        page = null;
        nameEdit.Clear();
        transcriptEdit.Clear();
        volumeEdit.Clear();
    }

    /// <summary>Sets the open edit of a field on its own item when the field stopped drawing, for example because the
    /// selection moved during the edit. The selection does not change. Call it once each frame before the pages
    /// draw.</summary>
    public void EndLostEdits(int frame)
    {
        if (Window.Session is not { } session)
        {
            return;
        }

        if (nameEdit.TakeLost(frame) is { } name)
        {
            SetName(session, name.Section, name.Start, name.Value, follow: false);
        }

        if (transcriptEdit.TakeLost(frame) is { } transcript)
        {
            SetTranscript(session, transcript.Section, transcript.Start, transcript.Value);
        }

        if (volumeEdit.TakeLost(frame) is { } volume)
        {
            SetVolume(session, volume.Section, volume.Start, volume.Value);
        }
    }

    public void Draw(SectionRef section)
    {
        if (Window.Session is not { } session)
        {
            return;
        }

        if (session.Edits.Get(section) == null)
        {
            PanelStates.Message(SchemaPage.NoSection);
            return;
        }

        if (PageOf(session.Edits, section) is not { } model)
        {
            NoPage(session.Edits, section);
            return;
        }

        var view = model.View;
        Item(session, view, Volatile.Read(ref model.Measured.Value));
        AudioPageParts.UsedBy(Window, Grid, Key + ".UsedBy", view.IniUsers, view.MissionUsers);
        AfterUsedBy(session, view);
    }

    /// <summary>The note of a <c>[Sound]</c> without a page, and the keys of the section.</summary>
    private void NoPage(EditSession session, SectionRef section)
    {
        if (Grid.BeginSection(Key + ".NoPage", Kind.Icon, Help.Title, true, Help))
        {
            Grid.NoteRow($"{EditorIcons.InfoCircle}  {AudioItemViews.NoPageReason(session, section)}");
            Grid.EndSection();
        }

        sectionPage.Draw(section);
    }

    /// <summary>The first section: the lock note, the rows of the item and the Delete button.</summary>
    private void Item(EditorSession session, AudioItemPageView view, ItemAudioView? measured)
    {
        if (!Grid.BeginSection(Key + ".Item", Kind.Icon, Help.Title, true, Help))
        {
            return;
        }

        var locked = CanEdit(view);
        var fieldLock = view.FieldLock ?? Window.Session?.NoEditReason;
        if (locked != null)
        {
            var more = fieldLock == null ? " A patch can still change its volume and its volume type." : " Play still plays it.";
            Grid.NoteRow($"{EditorIcons.Lock}  {locked}{more}");
        }

        Grid.Help(NameTip(Noun, locked != null));
        if (locked == null)
        {
            Grid.Row("Name", () => NameField(session, view));
        }
        else
        {
            Grid.Text("Name", view.Name);
        }

        AfterName(session, view);
        AudioRows(session, view, measured);
        Transcript(session, view, TranscriptLock(fieldLock));
        Volume(session, view, fieldLock);
        AfterVolume(session, view, fieldLock);
        Grid.Help(SourceTip);
        Grid.Text("Source", SourceText(view.Source, view.SpeechService));
        Grid.FullRow(() => DeleteButton(session, view, locked));
        Grid.EndSection();
    }

    /// <summary>The rows of the audio: its state with the Play button, and for audio that the game finds, the length,
    /// the format and the level bar.</summary>
    private void AudioRows(EditorSession session, AudioItemPageView view, ItemAudioView? measured)
    {
        var state = measured?.State ?? view.Audio.State;
        var (source, play) = PlayOf(session, view);
        Grid.Help(AudioTip);
        Grid.Row("Audio", () =>
        {
            ImGui.AlignTextToFramePadding();
            var silent = state is LineAudioState.Missing or LineAudioState.Unreadable;
            ImGui.TextColored(silent ? EditorTheme.Warning : EditorTheme.Text, AudioTexts.StateText(state));
            ImGui.SetItemTooltip(AudioTexts.StateTip(state));
            ImGui.SameLine();
            AudioPageParts.PlayButton(Window.Audio, view.Section, source, Noun, play);
        });
        if (view.Audio.Wav == null)
        {
            return;
        }

        Grid.Help(LengthTip);
        Grid.Text("Length", AudioTexts.LengthText(measured == null ? double.NaN : measured.Seconds ?? -1));
        Grid.Help(FormatTip);
        Grid.Text("Format", measured == null ? "" : FormatText(measured.Format, measured.SampleRate));
        if (measured is { RmsDb: { } rms, PeakDb: { } peak })
        {
            Grid.Help(LevelTip);
            Grid.Row("Level", () =>
            {
                ImGui.ProgressBar(LevelFraction(rms), new Vector2(-1, 0), LevelText(rms, peak));
                if (measured.Clipped == true)
                {
                    ImGui.TextColored(EditorTheme.Warning, "The audio has clipped samples, a sign of distortion.");
                }
            });
        }
    }

    /// <summary>The Transcript row: a multi-line field. Leaving the field sets the text through the plan. A locked row
    /// shows the text read-only.</summary>
    private void Transcript(EditorSession session, AudioItemPageView view, string? locked)
    {
        Grid.Help(TranscriptHelp(TranscriptTip, locked));
        if (locked != null && string.IsNullOrEmpty(view.Transcript))
        {
            Grid.Text("Transcript", null);
            return;
        }

        Grid.Row("Transcript", () =>
        {
            var current = view.Transcript ?? "";
            var text = transcriptEdit.ValueOr(view.Section, current);
            var size = new Vector2(-1, ImGui.GetTextLineHeight() * 4 + ImGui.GetStyle().FramePadding.Y * 2);
            var flags = locked != null ? ImGuiInputTextFlags.ReadOnly : ImGuiInputTextFlags.None;
            PushItemId(view.Section);
            ImGui.InputTextMultiline("##transcript", ref text, (uint)AudioItemViews.MaxTranscript * 4, size, flags);
            ImGui.PopID();
            if (locked != null)
            {
                return;
            }

            if (ImGui.IsItemActive())
            {
                transcriptEdit.Active(view.Section, current, text, ImGui.GetFrameCount());
                return;
            }

            transcriptEdit.End(view.Section);
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                SetTranscript(session, view.Section, current, text);
            }
        });
    }

    /// <summary>Sets the transcript of an item through the plan, when the text differs from the transcript before the
    /// edit.</summary>
    private void SetTranscript(EditorSession session, SectionRef section, string start, string text)
    {
        if (text.Trim() != start)
        {
            Window.Commands.Run(VoiceCommands.SetTranscript(session.Edits, section, text));
        }
    }

    /// <summary>The Volume row: a slider from the lowest volume to 0 dB. The end of the drag sets the volume through the
    /// plan, as one undo step.</summary>
    private void Volume(EditorSession session, AudioItemPageView view, string? locked)
    {
        Grid.Help(locked == null ? VolumeTip : $"{VolumeTip} {locked}");
        Grid.Row("Volume (dB)", () =>
        {
            var current = view.Attenuation ?? 0;
            var value = volumeEdit.ValueOr(view.Section, current);
            ImGui.BeginDisabled(locked != null);
            ImGui.SetNextItemWidth(-1);
            PushItemId(view.Section);
            ImGui.SliderInt("##volume", ref value, AudioItemViews.MinVolume, 0, "%d dB", ImGuiSliderFlags.AlwaysClamp);
            ImGui.PopID();
            ImGui.EndDisabled();
            if (ImGui.IsItemActive())
            {
                volumeEdit.Active(view.Section, current, value, ImGui.GetFrameCount());
                return;
            }

            volumeEdit.End(view.Section);
            if (locked == null && ImGui.IsItemDeactivatedAfterEdit())
            {
                SetVolume(session, view.Section, current, value);
            }
        });
    }

    /// <summary>Sets the volume of an item through the plan, when it differs from the volume before the edit.</summary>
    private void SetVolume(EditorSession session, SectionRef section, int start, int value)
    {
        if (value != start)
        {
            Window.Commands.Run(VoiceCommands.SetVolume(session.Edits, section, value));
        }
    }

    /// <summary>The Name field: Enter or a click outside renames the item through its plan.</summary>
    private void NameField(EditorSession session, AudioItemPageView view)
    {
        var text = nameEdit.ValueOr(view.Section, view.Name);
        ImGui.SetNextItemWidth(-1);
        PushItemId(view.Section);
        ImGui.InputText("##name", ref text, MaxName);
        ImGui.PopID();
        if (ImGui.IsItemActive())
        {
            nameEdit.Active(view.Section, view.Name, text, ImGui.GetFrameCount());
            return;
        }

        nameEdit.End(view.Section);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            SetName(session, view.Section, view.Name, text, follow: true);
        }
    }

    /// <summary>Renames an item through its plan, when the text gives a new name. A rename that changes other files
    /// asks first.</summary>
    /// <param name="follow">True to select the item after the rename.</param>
    private void SetName(EditorSession session, SectionRef section, string start, string text, bool follow)
    {
        var name = text.Trim();
        if (name.Length == 0 || name == start)
        {
            return;
        }

        var plan = VoiceCommands.RenameItem(session.Edits, section, name);
        if (plan.CanRun && plan.NeedsConfirmation)
        {
            dialog.Show(plan, rename: true, () => Rename(plan, follow));
        }
        else
        {
            Rename(plan, follow);
        }
    }

    /// <summary>The Delete button. A delete that leaves lines with "Missing" or gives warnings asks first.</summary>
    private void DeleteButton(EditorSession session, AudioItemPageView view, string? locked)
    {
        ImGui.BeginDisabled(locked != null);
        if (ImGui.Button($"{EditorIcons.TrashAlt}  Delete {Noun}"))
        {
            var plan = VoiceCommands.DeleteItem(session.Edits, view.Section);
            if (!plan.CanRun || plan.NeedsConfirmation)
            {
                dialog.Show(plan, rename: false, () => Delete(plan));
            }
            else
            {
                Delete(plan);
            }
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(locked ?? $"Delete the {Noun} and its audio. The lines that name it show Missing.");
        }
    }

    /// <summary>Runs a rename. When <paramref name="follow"/> is true, the selection follows the item to its new
    /// section.</summary>
    private void Rename(EditPlan plan, bool follow)
    {
        if (Window.Commands.Run(plan).Status != EditStatus.Refused && follow && plan.SelectAfter is { } renamed)
        {
            Window.Selection = renamed;
        }
    }

    /// <summary>Runs a delete. As in Unity, the delete clears the selection.</summary>
    private void Delete(EditPlan plan)
    {
        if (Window.Commands.Run(plan).Status == EditStatus.Applied)
        {
            Window.Selection = null;
        }
    }

    /// <summary>Why the user cannot rename or delete the item now, or null.</summary>
    private string? CanEdit(AudioItemPageView view) => view.LockReason ?? Window.Session?.NoEditReason;

    /// <summary>Gives the next field an ImGui id of its item. The field of another item then does not take the text or
    /// the state of this field. The rows of the page are not bound, so the grid gives each row only the id of its
    /// place.</summary>
    internal static void PushItemId(SectionRef section) => ImGui.PushID(section.ToString().ToLowerInvariant());

    /// <summary>The view of the page of a section, made again after each change of the edit view. A new view with audio
    /// starts the decode of the audio on a thread of its own.</summary>
    private Page? PageOf(EditSession edits, SectionRef section)
    {
        if (page is { } known && ReferenceEquals(known.Session, edits) && known.Revision == edits.Revision &&
            known.Section.Equals(section))
        {
            return page;
        }

        page = null;
        if (ViewOf(edits, section) is not { } view)
        {
            return null;
        }

        var measured = new StrongBox<ItemAudioView?>();
        page = new Page(edits, edits.Revision, section, view, measured);
        if (view.Audio.Wav != null)
        {
            OwnThread.Run(() => Volatile.Write(ref measured.Value, view.Audio.Measure()));
        }

        return page;
    }
}
