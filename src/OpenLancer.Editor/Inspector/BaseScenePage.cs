using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ImGuiNET;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Editing;
using OpenLancer.Editor.Missions;
using OpenLancer.Editor.Ui;
using OpenLancer.Editor.Ui.Fields;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Inspector page of a base scene: the <c>[CharacterEncounter]</c> of a base scene file (section F.1 of the dialogue
/// design). The completeness panel comes first (UI rule 12). Then come the scene with its name, base, room, the row
/// "Plays when the player enters" and the cutscene, the characters, the reserve spots and the mission lines that name
/// the scene. The panel adds the raw INI block with each section of the file. The page reads W, so an agent scene shows
/// before the save.
/// </summary>
/// <remarks>
/// <para>In 1.0, the page takes three hand edits, each through the plan of an agent tool (section 2.2, rule 11 of the
/// content plan): "Plays when the player enters" through the plan of <c>set_fields</c>, and the rename and the delete
/// through <see cref="BaseScenePlans"/>. The other rows are read-only. The raw INI block changes the other lines.</para>
/// <para>The other sections of the file, for example a <c>[Char]</c>, show their keys with a link to the scene.</para>
/// </remarks>
internal sealed class BaseScenePage(EditorWindow window, PropertyGrid grid, PlanDialog dialog)
{
    /// <summary>The key of the raw INI block of the page in the grid. "Go to" of a step opens it.</summary>
    internal const string RawKey = "Section.CharacterEncounter";

    private const string Key = "Section.BaseScene";

    /// <summary>The most characters that the Name field takes. The rename plan checks the rules of the name.</summary>
    private const uint MaxName = 64;

    /// <summary>The most spots of the room that the tooltip of the row names.</summary>
    private const int ShownSpots = 20;

    internal static readonly HelpText SceneHelp = new("Base scene",
        "A cutscene with characters in a room of a base, for example a talk in a bar. An Act_AddRTC line of a trigger " +
        "adds the scene to its room. Then it plays when the player enters the room.",
        "The file has a [CharacterEncounter] with the base, the room and the cutscene, a [Reserve] with free spots and " +
        "one [Char] for each character. Rename moves the file and changes the mission lines that name it. Delete " +
        "removes the file.");

    internal static readonly HelpText CompletenessHelp = new("Base scene completeness",
        "The four parts of a base scene: a base and a room, a room cutscene, characters with spots and a trigger that " +
        "adds the scene. Each missing step tells what is missing and why the game needs it.",
        "Nothing. The panel reads the scene. Go to selects the part, or opens the raw INI block, a mission or the " +
        "Missions tab.");

    internal static readonly HelpText CharactersHelp = new("Characters",
        "The characters that stand in the room during the scene, in file order. Each character is a [Char] of the file.",
        "Nothing in 1.0. Change the characters in the raw INI block, or ask an agent. The button of the Actor row " +
        "selects the [Char].");

    internal static readonly HelpText ReserveHelp = new("Reserve spots",
        "The free spots of the room for the characters without their own spot. The game gives these spots in order.",
        "Nothing in 1.0. Change the spot lines of the [Reserve] in the raw INI block.");

    internal static readonly HelpText LinesHelp = new("Mission lines",
        "The mission lines that name the scene. Act_AddRTC adds the scene to its room, Act_RemoveRTC removes it, and " +
        "Cnd_RTCDone waits for its end.",
        "Nothing. A click opens the mission at the line in the Mission tab.");

    /// <summary>The tooltip of the Name row of a scene that the mod can change.</summary>
    internal const string NameTip =
        "The file name of the scene without .ini. A new name moves the file and changes each mission line that names " +
        "it. Type the new name, then press Enter or click outside the field.";

    /// <summary>The tooltip of the Name row of a scene that the page cannot change. The note above the row tells
    /// why.</summary>
    internal const string LockedNameTip = "The file name of the scene without .ini. A mission line names the scene " +
                                          "with the path of the file.";

    /// <summary>The tooltip of the row "Plays when the player enters".</summary>
    internal const string AutoplayTip =
        "When this is on, the file has the autoplay line, and the scene plays when the player enters the room. When it " +
        "is off, the file has no autoplay line, and the scene does not start when the player enters.";

    private readonly SchemaPage sectionPage = new(window, grid);
    private readonly PageFieldEdit<string> nameEdit = new();
    private Page? page;

    /// <summary>The view of the page of a base scene, with the edit view that it came from.</summary>
    /// <param name="Revision">The revision of the edit view (see <see cref="EditSession.Revision"/>).</param>
    internal sealed record Page(EditSession Session, long Revision, SectionRef Section, BaseScenePageView View);

    /// <summary>True for a section that this page draws: each section of a base scene file. Only the
    /// <c>[CharacterEncounter]</c> has the full page.</summary>
    public static bool Shows(EditSession session, SectionRef section) => session.IsBaseSceneFile(section.Path);

    /// <summary>The sections of the raw INI block: each section of the file for the <c>[CharacterEncounter]</c>, else
    /// the section itself. Null for a section that has no base scene page.</summary>
    public static IReadOnlyList<SectionRef>? RawSections(EditSession session, SectionRef section) =>
        BaseSceneViews.IsPageSection(session, section) ? session.Sections(section.Path) : null;

    /// <summary>Forgets the view and the open edit of the Name field. Call it when the profile closes.</summary>
    public void Reset()
    {
        page = null;
        nameEdit.Clear();
    }

    /// <summary>Renames the scene of an open edit of the Name field when the field stopped drawing, for example because
    /// the selection moved during the edit. The selection does not change. Call it once each frame before the pages
    /// draw.</summary>
    public void EndLostEdits(int frame)
    {
        if (window.Session is { } session && nameEdit.TakeLost(frame) is { } name)
        {
            SetName(session, name.Section, name.Start, name.Value, follow: false);
        }
    }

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

        if (BaseSceneViews.EncounterOfPart(session.Edits, section) is { } encounter)
        {
            Part(section, encounter);
            return;
        }

        if (PageOf(session.Edits, section) is not { } model)
        {
            sectionPage.Draw(section);
            return;
        }

        var view = model.View;
        Completeness(view);
        Scene(session, view);
        Characters(view);
        Reserve(view);
        Lines(view);
    }

    /// <summary>A link to the scene of another section of the file, and the keys of the section.</summary>
    private void Part(SectionRef section, SectionRef encounter)
    {
        if (grid.BeginSection(Key + ".Part", ObjectKinds.BaseScene.Icon, "Base scene", true, SceneHelp))
        {
            grid.NoteRow($"{EditorIcons.InfoCircle}  This section is a part of a base scene. The page of the scene " +
                         "shows all of its parts.");
            grid.Reference("Base scene", ObjectKinds.BaseScene, Path.GetFileNameWithoutExtension(encounter.Path), null,
                encounter);
            grid.EndSection();
        }

        sectionPage.Draw(section);
    }

    /// <summary>The completeness panel at the top of the page, with an info icon. A missing step has "Go to".</summary>
    private void Completeness(BaseScenePageView view)
    {
        ImGui.Spacing();
        ImGui.Indent();
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, EditorTheme.Label);
        ImGui.Text(view.Completeness.Title);
        ImGui.PopStyleColor();
        ImGui.SameLine();
        InfoIcon.Draw("##base-scene-completeness-info", CompletenessHelp);
        CompletenessPanel.Draw("base-scene-completeness", view.Completeness, window.Settings.ShowBaseGameMessages, GoTo);
        ImGui.Unindent();
        ImGui.Spacing();
    }

    /// <summary>The first section: the lock note, the name, the file, the base, the room, the row "Plays when the
    /// player enters", the cutscene and the Delete button.</summary>
    private void Scene(EditorSession session, BaseScenePageView view)
    {
        if (!grid.BeginSection(Key + ".Scene", ObjectKinds.BaseScene.Icon, "Base scene", true, SceneHelp))
        {
            return;
        }

        var scene = view.Scene;
        var locked = CanEdit(view);
        if (locked != null)
        {
            grid.NoteRow($"{EditorIcons.Lock}  {locked}");
        }

        grid.Help(locked != null ? LockedNameTip : NameTip);
        if (locked != null)
        {
            grid.Text("Name", view.Name);
        }
        else
        {
            grid.Row("Name", () => NameField(session, view));
        }

        grid.Help("The install path of the file. A mission line names the scene with its path below DATA.");
        grid.Text("File", scene.File);
        grid.Help("The base of the Location line. In 1.0, change it in the raw INI block.");
        grid.Reference("Base", ObjectKinds.Base, scene.Base, null, view.BaseSection);
        grid.Help("The room of the Location line. The scene plays in this room. In 1.0, change it in the raw INI block.");
        grid.Reference("Room", ObjectKinds.Room, scene.Room, null, view.RoomSection);
        Autoplay(session, view);
        Cutscene(scene);
        grid.FullRow(() => DeleteButton(session, view, locked));
        grid.EndSection();
    }

    /// <summary>The Name field: Enter or a click outside renames the scene through its plan.</summary>
    private void NameField(EditorSession session, BaseScenePageView view)
    {
        var section = view.Scene.Encounter;
        var text = nameEdit.ValueOr(section, view.Name);
        ImGui.SetNextItemWidth(-1);
        AudioItemPage.PushItemId(section);
        ImGui.InputText("##name", ref text, MaxName);
        ImGui.PopID();
        if (ImGui.IsItemActive())
        {
            nameEdit.Active(section, view.Name, text, ImGui.GetFrameCount());
            return;
        }

        nameEdit.End(section);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            SetName(session, section, view.Name, text, follow: true);
        }
    }

    /// <summary>Renames a scene through its plan, when the text gives a new name. A rename that changes mission lines or
    /// has a warning asks first.</summary>
    /// <param name="follow">True to select the scene after the rename.</param>
    private void SetName(EditorSession session, SectionRef encounter, string start, string text, bool follow)
    {
        var name = text.Trim();
        if (name.Length == 0 || name == start)
        {
            return;
        }

        var plan = BaseScenePlans.Rename(session.Edits, encounter.Path, name);
        if (plan.CanRun && plan.NeedsConfirmation)
        {
            dialog.Show(plan, rename: true, () => Rename(plan, follow));
        }
        else
        {
            Rename(plan, follow);
        }
    }

    /// <summary>The row "Plays when the player enters": a checkbox that writes the autoplay line.</summary>
    private void Autoplay(EditorSession session, BaseScenePageView view)
    {
        var locked = view.AutoplayLock ?? window.Session?.NoEditReason;
        grid.Help(locked == null ? AutoplayTip : $"{AutoplayTip} {locked}");
        grid.Row("Plays when the player enters", () =>
        {
            var on = view.Scene.Autoplay;
            ImGui.BeginDisabled(locked != null);
            AudioItemPage.PushItemId(view.Scene.Encounter);
            var clicked = ImGui.Checkbox("##autoplay", ref on);
            ImGui.PopID();
            ImGui.EndDisabled();
            if (clicked && locked == null)
            {
                window.Commands.Run(BaseSceneCommands.SetAutoplay(session.Edits, view.Scene.Encounter, on));
            }
        });
    }

    /// <summary>The cutscene of the action line and "Open in Cutscene tab".</summary>
    private void Cutscene(BaseSceneView scene)
    {
        grid.Help("The room cutscene of the action line. The game plays it when the scene starts.");
        grid.Text("Cutscene", scene.Cutscene);
        grid.FullRow(() =>
        {
            ImGui.BeginDisabled(scene.Cutscene == null);
            if (ImGui.Button($"{EditorIcons.Film}  Open in Cutscene tab") && scene.Cutscene is { } path)
            {
                window.Cutscenes.OpenAndShow(path);
            }

            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(scene.Cutscene == null
                    ? "The scene has no action line."
                    : "Open the cutscene in the Cutscene tab.");
            }
        });
    }

    /// <summary>The Delete button. A delete that leaves mission lines with "Missing" asks first.</summary>
    private void DeleteButton(EditorSession session, BaseScenePageView view, string? locked)
    {
        ImGui.BeginDisabled(locked != null);
        if (ImGui.Button($"{EditorIcons.TrashAlt}  Delete base scene"))
        {
            var plan = BaseScenePlans.Delete(session.Edits, [view.Scene.File]);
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
            ImGui.SetTooltip(locked ?? "Delete the file of the scene and each new character that only this scene names. " +
                "The mission lines that name the scene show Missing.");
        }
    }

    /// <summary>One group of rows for each character: the actor with a button that selects its [Char], the NPC, the
    /// costume, the spot and the fidget.</summary>
    private void Characters(BaseScenePageView view)
    {
        var count = view.Characters.Count.ToString(CultureInfo.InvariantCulture);
        if (!grid.BeginSection(Key + ".Characters", ObjectKinds.Character.Icon, $"Characters ({count})", true,
                CharactersHelp))
        {
            return;
        }

        if (view.Characters.Count == 0)
        {
            grid.NoteRow("The scene has no characters.");
        }

        for (var i = 0; i < view.Characters.Count; i++)
        {
            var character = view.Characters[i];
            var c = character.View;
            grid.SubHeading($"Character {(i + 1).ToString(CultureInfo.InvariantCulture)}");
            grid.Help("The actor binds the character to a character entity of the cutscene. The button selects the [Char].");
            grid.Reference("Actor", ObjectKinds.Character, c.Actor, null, c.Section);
            if (c.NpcSection != null)
            {
                grid.Help("The character of specific_npc.ini. The button selects its [NPC].");
                grid.Reference("NPC", ObjectKinds.Character, c.NpcSection.Id.Key, null, c.NpcSection);
                grid.Help("The costume of the character: the base_appr line of its [NPC].");
                grid.Text("Costume", c.Costume);
            }
            else
            {
                grid.Help(character.RoomRole
                    ? "The game shows the character of the room that has the actor as its role."
                    : "The game finds no character for this [Char]. The completeness panel tells why.");
                grid.Text("NPC", character.RoomRole ? $"The {c.Actor} of the room" : c.Npc);
            }

            if (!character.SpotInRoom)
            {
                grid.SetNextNote($"The room has no spot {c.Spot}. The game reads it as no spot, so the character takes " +
                                 "the next free spot of the reserve.");
            }

            grid.Help("The spot of the character in the room. A character without a spot takes the next free spot of the " +
                      "reserve.");
            grid.Text("Spot", c.Spot ?? "Next free spot of the reserve");
            grid.Help("The cutscene that the character plays while it stands at its spot.");
            grid.Text("Fidget", c.Fidget);
        }

        grid.EndSection();
    }

    /// <summary>The spots of the reserve, and the spots that the room has.</summary>
    private void Reserve(BaseScenePageView view)
    {
        var scene = view.Scene;
        var count = scene.Reserve.Count.ToString(CultureInfo.InvariantCulture);
        if (!grid.BeginSection(Key + ".Reserve", EditorIcons.MapMarkerAlt, $"Reserve spots ({count})", true,
                ReserveHelp))
        {
            return;
        }

        if (scene.Reserve.Count == 0)
        {
            grid.NoteRow("The scene has no reserve spots.");
        }

        for (var i = 0; i < scene.Reserve.Count; i++)
        {
            var spot = scene.Reserve[i];
            if (scene.RoomSpots != null && !scene.RoomSpots.Contains(spot, StringComparer.OrdinalIgnoreCase))
            {
                grid.SetNextNote($"The room has no spot {spot}. The game drops it from the reserve.");
            }

            grid.Text($"Spot {(i + 1).ToString(CultureInfo.InvariantCulture)}", spot);
        }

        grid.Help(RoomSpotsText(scene.RoomSpots));
        grid.Text("Spots of the room", scene.RoomSpots == null
            ? null
            : $"{scene.RoomSpots.Count.ToString(CultureInfo.InvariantCulture)} spots");
        grid.EndSection();
    }

    /// <summary>The tooltip of the row "Spots of the room": the names of the first spots.</summary>
    internal static string RoomSpotsText(IReadOnlyList<string>? spots)
    {
        if (spots == null)
        {
            return "The game has no such room, or the room has no set script, so the editor finds no spots.";
        }

        if (spots.Count == 0)
        {
            return "The set script of the room has no spots.";
        }

        var names = string.Join(", ", spots.Take(ShownSpots));
        var more = spots.Count > ShownSpots
            ? $" and {(spots.Count - ShownSpots).ToString(CultureInfo.InvariantCulture)} more"
            : "";
        return $"The spots of the set script of the room: {names}{more}.";
    }

    /// <summary>The mission lines that add, remove and wait for the scene. A click opens the mission at the line.</summary>
    private void Lines(BaseScenePageView view)
    {
        var count = (view.AddedBy.Count + view.RemovedBy.Count + view.WaitedBy.Count).ToString(CultureInfo.InvariantCulture);
        if (!grid.BeginSection(Key + ".Lines", EditorIcons.Link, $"Mission lines ({count})", true, LinesHelp))
        {
            return;
        }

        if (view.AddedBy.Count == 0)
        {
            grid.NoteRow("No trigger adds the scene, so the game never plays it.");
        }

        LineRows("Added by", view.AddedBy);
        LineRows("Removed by", view.RemovedBy);
        LineRows("Waits for its end", view.WaitedBy);
        grid.EndSection();
    }

    private void LineRows(string label, IReadOnlyList<MissionNameUse> uses)
    {
        foreach (var use in uses)
        {
            if (grid.Link(label, $"{Path.GetFileName(use.Script)}: {use.Section.Id.Key ?? use.Section.Id.Type}",
                    "Open the mission at this line in the Mission tab."))
            {
                window.Missions.GoTo(use.Section, use.Row);
            }
        }
    }

    /// <summary>Runs a rename. When <paramref name="follow"/> is true, the selection follows the scene to its new
    /// file.</summary>
    private void Rename(EditPlan plan, bool follow)
    {
        if (window.Commands.Run(plan).Status != EditStatus.Refused && follow && plan.SelectAfter is { } renamed)
        {
            window.Selection = renamed;
        }
    }

    /// <summary>Runs a delete. As in Unity, the delete clears the selection.</summary>
    private void Delete(EditPlan plan)
    {
        if (window.Commands.Run(plan).Status == EditStatus.Applied)
        {
            window.Selection = null;
        }
    }

    /// <summary>Why the user cannot rename or delete the scene now, or null.</summary>
    private string? CanEdit(BaseScenePageView view) => view.LockReason ?? window.Session?.NoEditReason;

    /// <summary>Goes to the target of a step: a section of the file, the raw INI block, a mission or the Missions
    /// tab.</summary>
    private void GoTo(object target)
    {
        switch (target)
        {
            case SectionRef section:
                window.GoTo(section);
                break;
            case BaseScenePagePart.RawIni:
                grid.RequestSection(RawKey + ".RawIni");
                break;
            case MissionRef mission:
                window.Missions.OpenMission(mission.Script, show: true);
                break;
            case BaseScenePagePart.Missions:
                window.ShowPanel(MissionWorkspace.BrowserId);
                break;
        }
    }

    /// <summary>The view of the page of a scene, made again after each change of the edit view.</summary>
    private Page? PageOf(EditSession edits, SectionRef section)
    {
        if (page is { } known && ReferenceEquals(known.Session, edits) && known.Revision == edits.Revision &&
            known.Section.Equals(section))
        {
            return page;
        }

        page = BaseSceneViews.Page(edits, section) is { } view ? new Page(edits, edits.Revision, section, view) : null;
        return page;
    }
}
