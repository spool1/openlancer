using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using ImGuiNET;
using LibreLancer.Dialogs;
using LibreLancer.ImUI;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor.Editing;
using OpenLancer.Editor.Logs;
using OpenLancer.Editor.Ui;
using OpenLancer.Editor.Ui.Fields;
using OpenLancer.Runtime.Audio;
using OpenLancer.Studio;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Inspector page of a voice: a <c>[Voice]</c> of a voices file (section F.1 of the dialogue design). The
/// completeness panel comes first (UI rule 12). Then come the name, the face animation and the voices file, the comm
/// lines with a Play button for each, and the lines that name the voice. The closed section "Advanced" has the raw
/// <c>script</c> lines. The panel adds the raw INI block. The page reads W, so an agent voice shows before the save.
/// </summary>
/// <remarks>
/// <para>A voice of the base game or of a lower mod is read-only, and Play works for it. A voice of the active mod takes
/// four hand edits, each through a command of <see cref="VoiceCommands"/>: a new name, a face, and "Import audio...",
/// which adds a comm line from a file that the user picks (section 2.2, rule 11 of the content plan).</para>
/// <para>An <c>extend</c> section and a section that the game drops have no voice page. They show their keys with a
/// note (see <see cref="VoiceViews.NoPageReason"/>).</para>
/// </remarks>
internal sealed class VoicePage(EditorWindow window, PropertyGrid grid)
{
    private const string Key = "Section.Voice";

    /// <summary>The most characters of a transcript that a line row shows.</summary>
    internal const int TranscriptChars = 40;

    /// <summary>The most mission lines that the Used by section shows.</summary>
    private const int MaxMissionRows = 100;

    /// <summary>The most characters that the Name field takes. The rename plan checks the rules of a voice name.</summary>
    private const uint MaxName = 64;

    /// <summary>The most rows that the line list shows before it scrolls.</summary>
    private const int VisibleLines = 12;

    internal static readonly HelpText CompletenessHelp = new("Voice completeness",
        "The three parts that a voice needs: its [Voice] section, its audio file and comm lines with audio. Each " +
        "missing step tells what is missing and why the game needs it.",
        "Nothing. The panel reads the voice. Go to selects the item of a step, and Import audio adds a comm line.");

    internal static readonly HelpText VoiceHelp = new("Voice",
        "A speaker of comm lines. A mission line names the voice, and the game plays the audio of each comm line from " +
        "the bank of the voice. The face sets the animation of the head and the body in the comm window.",
        "The Name row renames the voice, its bank and each line that names it. The Face animation row writes the " +
        "script lines of the [Voice].");

    internal static readonly HelpText LinesHelp = new("Comm lines",
        "The comm lines of the voice that the game keeps, in load order. Each line has a name, the audio in the bank " +
        "and a transcript that only the editor shows.",
        "Import audio adds a [Sound] to the voices file of the mod and the audio to the bank. It also adds an entry " +
        @"with the source of the audio to audio\lines.json. Play writes nothing.");

    /// <summary>The tooltip of the Name row of a voice that the mod can change.</summary>
    internal const string NameTip =
        "The nickname of the voice. A new name also renames the bank and changes each line that names the voice. " +
        "Enter sets it.";

    /// <summary>The tooltip of the Name row of a voice that the page cannot change. The note above the row tells
    /// why.</summary>
    internal const string LockedNameTip = "The nickname of the voice. A mission line names the voice with it.";

    /// <summary>The tooltip of the Face animation row.</summary>
    internal const string FaceTip =
        "The animation of the head and the body in the comm window. Male and Female use the animations of a new " +
        "voice. 'Same as' copies the animation lines of another voice. Advanced shows the script lines.";

    /// <summary>The tooltip of the Voices file row.</summary>
    internal const string FileTip = "The voices file that holds the [Voice] section. A voice of the mod is in its own file.";

    /// <summary>The tooltip of the button "Import audio...".</summary>
    internal const string ImportTip =
        "Pick an audio file. The editor adds it as a new comm line of this voice. It takes WAV, MP3, Ogg and FLAC " +
        "files and makes 22,050 Hz mono audio.";

    /// <summary>The tooltip of a Play button that cannot play.</summary>
    internal const string NoAudioTip = "The line has no audio that the game can play.";

    /// <summary>The tooltip of the Play button of a line that does not play now: what Play plays.</summary>
    internal static string PlayTip(LinePlaySource source) => source switch
    {
        LinePlaySource.None => NoAudioTip,
        LinePlaySource.Staged => "Play the line from memory. The game plays it after the save.",
        LinePlaySource.LooseFile => "Play the loose file of the line, as the retail games play it.",
        _ => "Play the line as the game plays it.",
    };

    /// <summary>The file types of the file dialog of "Import audio...".</summary>
    private static readonly FileDialogFilters AudioFilters =
        new(new FileFilter("Audio files", AudioImport.Extensions.Select(e => e.TrimStart('.')).First(),
            AudioImport.Extensions.Skip(1).Select(e => e.TrimStart('.')).ToArray()));

    private readonly SchemaPage sectionPage = new(window, grid);
    private Page? page;
    private string? nameEdit;

    /// <summary>The view of the page of a voice, with the edit view that it came from and the lengths of the
    /// lines.</summary>
    /// <param name="Revision">The revision of the edit view (see <see cref="EditSession.Revision"/>).</param>
    /// <param name="Lengths">The length of the audio of each line in seconds. A thread of its own measures them, so a
    /// length is NaN until it is known, and negative when the decoder cannot read the audio.</param>
    internal sealed record Page(EditSession Session, long Revision, SectionRef Section, VoicePageView View,
        double[] Lengths);

    /// <summary>True for a section that has this page: a <c>[Voice]</c> of a voices file.</summary>
    public static bool Shows(EditSession session, SectionRef section) => VoiceViews.IsVoiceSection(session, section);

    /// <summary>The audio state of a line in plain words.</summary>
    internal static string StateText(LineAudioState state) => state switch
    {
        LineAudioState.Ok => "Audio",
        LineAudioState.Unsaved => "Unsaved",
        LineAudioState.LooseFile => "Loose file",
        LineAudioState.Missing => "No audio",
        _ => "Cannot play",
    };

    /// <summary>The tooltip of the audio state of a line: what the game does with it.</summary>
    internal static string StateTip(LineAudioState state) => state switch
    {
        LineAudioState.Ok => "The bank has the audio of the line, and the game plays it.",
        LineAudioState.Unsaved => "The bank has new audio for the line. The game plays it after the save.",
        LineAudioState.LooseFile => "The voice has no bank, so the retail games play the loose file of the line. " +
                                    "OpenLancer Play plays only the bank.",
        LineAudioState.Missing => "The game finds no audio for the line, so the line is silent.",
        _ => "The game cannot play the audio of the line, so the line is silent.",
    };

    /// <summary>The length of a line: "2.35 s", an empty text while it is not known, and "?" when the decoder cannot
    /// read the audio.</summary>
    internal static string LengthText(double seconds) =>
        double.IsNaN(seconds) ? "" : seconds < 0 ? "?" : seconds.ToString("0.00", CultureInfo.InvariantCulture) + " s";

    /// <summary>The start of a transcript for a line row: at most <see cref="TranscriptChars"/> characters of its first
    /// line, with "..." when the text is longer.</summary>
    internal static string TranscriptStart(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript))
        {
            return "";
        }

        var text = transcript.Trim();
        var line = text.Split('\n')[0].TrimEnd();
        return line.Length > TranscriptChars ? line[..TranscriptChars].TrimEnd() + "..." :
            line.Length < text.Length ? line + "..." : line;
    }

    /// <summary>
    /// The plan of "Import audio...": the file at a path that the user picked becomes a new comm line of the voice,
    /// with the first free name and no transcript (see <see cref="VoiceCommands.ImportLine"/>). Null with the error when
    /// the file does not read or the import refuses it.
    /// </summary>
    internal static EditPlan? ImportPlan(EditSession session, string voice, string path, out string? error)
    {
        try
        {
            error = null;
            return VoiceCommands.ImportLine(session, voice, path);
        }
        catch (EditException e)
        {
            error = e.Error.Message;
            return null;
        }
    }

    /// <summary>The length of the audio of each line in seconds, or a negative number when the decoder cannot read
    /// it. NaN for a line without audio.</summary>
    internal static void MeasureLengths(IReadOnlyList<VoiceLineView> lines, double[] lengths, CancellationToken cancel)
    {
        for (var i = 0; i < lines.Count && !cancel.IsCancellationRequested; i++)
        {
            if (lines[i].Wav is not { } wav)
            {
                continue;
            }

            var facts = AudioImport.Describe(new AudioSource(lines[i].Name + ".wav", wav, ""), out _);
            Interlocked.Exchange(ref lengths[i], facts?.Seconds ?? -1);
        }
    }

    /// <summary>Ends the measure of the lengths and forgets the view. Call it when the profile closes.</summary>
    public void Reset()
    {
        page = null;
        nameEdit = null;
        measure?.Cancel();
        measure = null;
    }

    private CancellationTokenSource? measure;

    public void Draw(SectionRef section)
    {
        if (window.Session is not { } session)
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
        Completeness(view);
        Identity(session, view);
        Lines(session, model);
        UsedBy(view);
        Advanced(view);
    }

    /// <summary>The note of a <c>[Voice]</c> without a voice page, a link to the voice of an <c>extend</c> section, and
    /// the keys of the section.</summary>
    private void NoPage(EditSession session, SectionRef section)
    {
        var reason = VoiceViews.NoPageReason(session, section, out var voice);
        if (grid.BeginSection(Key + ".NoPage", ObjectKinds.Voice.Icon, "Voice", true, VoiceHelp))
        {
            grid.NoteRow($"{EditorIcons.InfoCircle}  {reason}");
            if (voice != null)
            {
                grid.Reference("Voice", ObjectKinds.Voice, voice.Id.Key, null, voice);
            }

            grid.EndSection();
        }

        sectionPage.Draw(section);
    }

    /// <summary>The completeness panel at the top of the page, with an info icon. A missing step has "Go to" or
    /// "Import audio...".</summary>
    private void Completeness(VoicePageView view)
    {
        ImGui.Spacing();
        ImGui.Indent();
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, EditorTheme.Label);
        ImGui.Text(view.Completeness.Title);
        ImGui.PopStyleColor();
        ImGui.SameLine();
        InfoIcon.Draw("##voice-completeness-info", CompletenessHelp);
        CompletenessPanel.Draw("voice-completeness", view.Completeness, false, GoTo,
            step => step.Fix == VoiceViews.ImportFix && CanEdit(view) == null
                ? [("Import audio...", () => StartImport(view.Nickname))]
                : []);
        ImGui.Unindent();
        ImGui.Spacing();
    }

    /// <summary>The name, the face animation and the voices file. A voice that the mod cannot change shows the
    /// reason, and its rows are read-only.</summary>
    private void Identity(EditorSession session, VoicePageView view)
    {
        if (!grid.BeginSection(Key + ".Voice", ObjectKinds.Voice.Icon, "Voice", true, VoiceHelp))
        {
            return;
        }

        var locked = CanEdit(view);
        if (locked != null)
        {
            grid.NoteRow($"{EditorIcons.Lock}  {locked} Play still plays its comm lines.");
        }

        grid.Help(locked != null ? LockedNameTip : NameTip);
        if (locked != null)
        {
            grid.Text("Name", view.Nickname);
        }
        else
        {
            grid.Row("Name", () => NameField(session, view));
        }

        grid.Help(FaceTip);
        if (locked != null)
        {
            grid.Text("Face animation", view.Face.Label);
        }
        else
        {
            grid.Row("Face animation", () => FaceField(session, view));
        }

        grid.Help(FileTip);
        grid.Text("Voices file", view.File);
        grid.EndSection();
    }

    /// <summary>The Name field: Enter or a click outside renames the voice through its plan.</summary>
    private void NameField(EditorSession session, VoicePageView view)
    {
        var text = nameEdit ?? view.Nickname;
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##name", ref text, MaxName);
        if (ImGui.IsItemActive())
        {
            nameEdit = text;
            return;
        }

        nameEdit = null;
        if (ImGui.IsItemDeactivatedAfterEdit() && text.Trim() != view.Nickname && text.Trim().Length > 0)
        {
            var plan = VoiceCommands.RenameVoice(session.Edits, view.Nickname, text.Trim());
            if (window.Commands.Run(plan).Status != EditStatus.Refused && plan.SelectAfter is { } renamed)
            {
                window.Selection = renamed;
            }
        }
    }

    /// <summary>The Face animation dropdown: each choice writes its script lines through the field plan.</summary>
    private void FaceField(EditorSession session, VoicePageView view)
    {
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo("##face", view.Face.Label))
        {
            return;
        }

        foreach (var choice in view.FaceChoices)
        {
            var current = choice.Label == view.Face.Label;
            if (ImGui.Selectable(choice.Label, current) && !current)
            {
                window.Commands.Run(VoiceCommands.SetFace(session.Edits, view.Section, choice));
            }
        }

        ImGui.EndCombo();
    }

    /// <summary>The comm lines: "Import audio..." and one row for each line with its name, length, audio state, Play
    /// button and the start of its transcript. The list scrolls when it has many lines.</summary>
    private void Lines(EditorSession session, Page model)
    {
        var view = model.View;
        if (!grid.BeginSection(Key + ".Lines", ObjectKinds.CommLine.Icon,
                $"Comm lines ({view.Lines.Count.ToString(CultureInfo.InvariantCulture)})", true, LinesHelp))
        {
            return;
        }

        grid.FullRow(() =>
        {
            var locked = CanEdit(view);
            ImGui.BeginDisabled(locked != null);
            if (ImGui.Button($"{EditorIcons.FileImport}  Import audio..."))
            {
                StartImport(view.Nickname);
            }

            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(locked ?? ImportTip);
            }
        });

        if (view.Lines.Count == 0)
        {
            grid.NoteRow("The voice has no comm lines.");
        }
        else
        {
            grid.FullRow(() => LineTable(session, model));
        }

        grid.EndSection();
    }

    private void LineTable(EditorSession session, Page model)
    {
        var view = model.View;
        var rowHeight = ImGui.GetFrameHeightWithSpacing();
        var height = (Math.Min(view.Lines.Count, VisibleLines) + 1) * rowHeight;
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY |
                                      ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable("##lines", 5, flags, new System.Numerics.Vector2(0, height)))
        {
            return;
        }

        var scale = ImGuiHelper.Scale;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Line", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Length", ImGuiTableColumnFlags.WidthFixed, MathF.Truncate(56 * scale));
        ImGui.TableSetupColumn("Audio", ImGuiTableColumnFlags.WidthFixed, MathF.Truncate(76 * scale));
        ImGui.TableSetupColumn("##play", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        ImGui.TableSetupColumn("Transcript", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableHeadersRow();
        var clipper = new ImGuiListClipper();
        clipper.Begin(view.Lines.Count);
        while (clipper.Step())
        {
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                LineRow(session, view, view.Lines[i], Volatile.Read(ref model.Lengths[i]), i);
            }
        }

        clipper.End();
        ImGui.EndTable();
    }

    private void LineRow(EditorSession session, VoicePageView view, VoiceLineView line, double seconds, int index)
    {
        ImGui.PushID(index);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        if (ImGui.Selectable(line.Name, Equals(window.Selection, line.Section)))
        {
            window.Selection = line.Section;
        }

        ImGui.SetItemTooltip("Select the [Sound] of this comm line.");
        ImGui.TableNextColumn();
        ImGui.Text(LengthText(seconds));
        ImGui.TableNextColumn();
        var silent = line.Audio is LineAudioState.Missing or LineAudioState.Unreadable;
        ImGui.TextColored(silent ? EditorTheme.Warning : EditorTheme.Text, StateText(line.Audio));
        ImGui.SetItemTooltip(StateTip(line.Audio));
        ImGui.TableNextColumn();
        PlayButton(session, view, line);
        ImGui.TableNextColumn();
        var start = TranscriptStart(line.Transcript);
        ImGui.TextDisabled(start);
        if (start.Length > 0 && start != line.Transcript?.Trim())
        {
            ImGui.SetItemTooltip(line.Transcript!.Trim());
        }

        ImGui.PopID();
    }

    /// <summary>The Play button of a line. A playing line shows Stop. A line of W that the session did not save plays
    /// its bytes, and a saved line plays from the loaded game data (see <see cref="EditorAudio.SourceOf"/>).</summary>
    private void PlayButton(EditorSession session, VoicePageView view, VoiceLineView line)
    {
        var audio = window.Audio;
        var loaded = !session.IsBusy && EditorAudio.HasLine(session.GameData, view.Nickname, line.Name);
        var source = EditorAudio.SourceOf(line.Audio, loaded);
        var playing = audio.IsPlaying(line.Section);
        ImGui.BeginDisabled(source == LinePlaySource.None);
        if (ImGui.SmallButton(playing ? $"{EditorIcons.Stop}##play" : $"{EditorIcons.Play}##play"))
        {
            if (playing)
            {
                audio.Stop();
            }
            else if (source == LinePlaySource.Loaded)
            {
                audio.PlayLoaded(line.Section, session.GameData!, view.Nickname, line.Name, line.Attenuation ?? 0);
            }
            else if (line.Wav != null)
            {
                audio.PlayBytes(line.Section, line.Wav, line.Attenuation ?? 0);
            }
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(playing ? "Stop the line." : PlayTip(source));
        }
    }

    /// <summary>The lines of the INI files and of the mission scripts that name the voice. A row of an INI line selects
    /// its section. A row of a mission line opens the mission at the line in the Mission tab.</summary>
    private void UsedBy(VoicePageView view)
    {
        var count = view.IniUsers.Count + view.MissionUsers.Count;
        if (count == 0)
        {
            return;
        }

        using (grid.Bind(null))
        {
            if (!grid.BeginSection(Key + ".UsedBy", EditorIcons.Link,
                    $"Used by ({count.ToString(CultureInfo.InvariantCulture)})"))
            {
                return;
            }

            foreach (var use in view.IniUsers.Take(MaxMissionRows))
            {
                grid.Reference(use.Key, ObjectKinds.OfSection(use.Section.Id.Type),
                    use.Section.Id.Key ?? $"[{use.Section.Id.Type}]", Path.GetFileName(use.Section.Path), use.Section);
            }

            foreach (var use in view.MissionUsers.Take(MaxMissionRows))
            {
                if (grid.Link(Path.GetFileName(use.Script), $"{use.Section.Id.Key ?? use.Section.Id.Type}: {use.Key}",
                        "Open the mission at this line in the Mission tab."))
                {
                    window.Missions.GoTo(use.Section, use.Row);
                }
            }

            var more = Math.Max(0, view.IniUsers.Count - MaxMissionRows) +
                       Math.Max(0, view.MissionUsers.Count - MaxMissionRows);
            if (more > 0)
            {
                grid.Text("More", $"{more.ToString(CultureInfo.InvariantCulture)} more lines");
            }

            grid.EndSection();
        }
    }

    /// <summary>The closed section "Advanced": the raw <c>script</c> lines of the face (UI rule 4).</summary>
    private void Advanced(VoicePageView view)
    {
        if (!grid.BeginSection(Key + ".Advanced", EditorIcons.Cog, "Advanced", false))
        {
            return;
        }

        if (view.Scripts.Count == 0)
        {
            grid.Help("The [Voice] has no script lines, so the comm window shows no face animation.");
            grid.Text("Animation", null);
        }

        for (var i = 0; i < view.Scripts.Count; i++)
        {
            grid.Help("A script line of the [Voice]: an animation of the head or the body in the comm window. The " +
                      "Face animation row writes these lines.");
            grid.Text($"Animation {(i + 1).ToString(CultureInfo.InvariantCulture)}", view.Scripts[i]);
        }

        grid.EndSection();
    }

    /// <summary>Why the user cannot change the voice now, or null.</summary>
    private string? CanEdit(VoicePageView view) => view.LockReason ?? window.Session?.NoEditReason;

    /// <summary>Opens the file dialog of "Import audio...". The pick runs the plan on the UI thread.</summary>
    private void StartImport(string voice)
    {
        FileDialog.Open(path =>
        {
            if (path != null)
            {
                window.QueueUIThread(() => Import(voice, path));
            }
        }, AudioFilters);
    }

    private void Import(string voice, string path)
    {
        if (window.Session is not { } session)
        {
            return;
        }

        if (ImportPlan(session.Edits, voice, path, out var error) is { } plan)
        {
            window.Commands.Run(plan);
        }
        else
        {
            window.Log.Add(ConsoleSeverity.Error, CommandRunner.Source, error!);
        }
    }

    private void GoTo(object target)
    {
        if (target is SectionRef section)
        {
            window.GoTo(section);
        }
    }

    /// <summary>The view of the page of a voice, made again after each change of the edit view. A new view starts the
    /// measure of the lengths of its lines on a thread of its own.</summary>
    private Page? PageOf(EditSession edits, SectionRef section)
    {
        if (page is { } known && ReferenceEquals(known.Session, edits) && known.Revision == edits.Revision &&
            known.Section.Equals(section))
        {
            return page;
        }

        measure?.Cancel();
        measure = null;
        page = null;
        if (VoiceViews.Page(edits, section) is not { } view)
        {
            return null;
        }

        var lengths = Enumerable.Repeat(double.NaN, view.Lines.Count).ToArray();
        page = new Page(edits, edits.Revision, section, view, lengths);
        if (view.Lines.Any(l => l.Wav != null))
        {
            var cancel = measure = new CancellationTokenSource();
            OwnThread.Run(() => MeasureLengths(view.Lines, lengths, cancel.Token));
        }

        return page;
    }
}
