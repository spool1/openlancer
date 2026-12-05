using System.Linq;
using System.Numerics;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Agent;
using OpenLancer.Editor.Cutscene;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// Follow mode of the agent edits (section 8.5 of the MCP1 design, decisions D719 and D720), with the editor host and a
/// fake view of the window. With follow mode on, the editor opens and frames the item of each agent edit, also in the
/// Mission tab, in the Cutscene tab and in the Database, and the selection follows Unity. With follow mode off, the agent
/// never changes the view or the selection, except that a selected section that an agent edit removes goes.
/// </summary>
public sealed class FollowModeTests
{
    private const string Zone = """{ "system": "Li01", "shape": "sphere", "position": [0, 0, 0], "nickname": "Zone_test_01" }""";

    private static readonly SectionRef Dock = SceneWorkspace.Object("Li01_dock");
    private static readonly SectionRef Hole = SceneWorkspace.Zone("Zone_hole");

    private static (TestWorkspace Ws, EditSession Session, FakeAgentEditor Editor, EditorAgentHost Host) Editor(
        TestWorkspace? workspace = null)
    {
        var ws = workspace ?? SceneWorkspace.Create();
        var session = ws.Session("act");
        var editor = new FakeAgentEditor { Edits = session };
        return (ws, session, editor, new EditorAgentHost(editor));
    }

    [Fact]
    public void FollowModeIsOnByDefault()
    {
        var editor = new FakeAgentEditor();

        Assert.True(editor.Settings.FollowAgent);
        Assert.True(editor.Follow.On);
        Assert.Empty(SteLint.Problems(AgentFollow.Tip));
    }

    /// <summary>The settings file keeps the last value that the user clicked. A stop by a camera input or a selection of
    /// the user does not change it, and a settings file without the value gives on.</summary>
    [Fact]
    public void TheSettingsFileKeepsTheClickOfTheUser()
    {
        var settings = OpenLancer.Editor.EditorSettings.Transient();
        var follow = new AgentFollow(settings.Agent, new FakeFollowView());

        follow.Stop();
        Assert.True(OpenLancer.Editor.EditorSettings.Parse(settings.ToJson(), System.DateTime.UtcNow).Agent.FollowAgent);
        follow.Set(false);
        Assert.False(OpenLancer.Editor.EditorSettings.Parse(settings.ToJson(), System.DateTime.UtcNow).Agent.FollowAgent);
        Assert.True(OpenLancer.Editor.EditorSettings.Parse("""{ "Agent": { "Port": 47815 } }""", System.DateTime.UtcNow).Agent.FollowAgent);
    }

    /// <summary>An agent create opens the system of the new item, selects it and frames it, as a create of the user
    /// selects the new item (decision D249).</summary>
    [Fact]
    public void AnAgentCreateSelectsAndFramesTheNewItem()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        var view = editor.FollowView;
        view.Selection = new FakeSceneItem(Hole);

        Ok(host, "scene_create_zone", Zone);

        var zone = SceneWorkspace.Zone("Zone_test_01");
        Assert.Equal([(zone, "Li01", true)], view.Shown);
        Assert.Equal(new FakeSceneItem(zone), view.Selection);
    }

    /// <summary>An item without a place in the Scene, for example a loadout, shows in the Inspector. The view does not
    /// change.</summary>
    [Fact]
    public void AnItemWithoutAPlaceInTheSceneShowsInTheInspector()
    {
        var (ws, _, editor, host) = Editor(BuilderWorkspace.Create());
        using var _ = ws;

        Ok(host, "create_loadout", """{ "nickname": "lo_new", "archetype": "station1" }""");

        Assert.Empty(editor.FollowView.Shown);
        Assert.Equal(BuilderWorkspace.Loadout("lo_new"), editor.FollowView.Selection);
    }

    /// <summary>A change of an item frames it and keeps the selection.</summary>
    [Fact]
    public void AChangeFramesTheItemAndKeepsTheSelection()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        var view = editor.FollowView;
        view.Selection = new FakeSceneItem(Hole);

        Ok(host, "set_fields", """{ "ref": "obj:Li01_dock", "fields": { "pos": [1, 2, 3] } }""");

        Assert.Equal([(Dock, "Li01", false)], view.Shown);
        Assert.Equal(new FakeSceneItem(Hole), view.Selection);
    }

    /// <summary>An agent delete clears the selection, as a delete of the user does. An undo of the agent then selects the
    /// first item of the delete again.</summary>
    [Fact]
    public void ADeleteClearsTheSelectionAndAnAgentUndoSelectsTheItemAgain()
    {
        var (ws, session, editor, host) = Editor();
        using var _ = ws;
        var view = editor.FollowView;
        view.Selection = new FakeSceneItem(Hole);

        Ok(host, "delete_items", """{ "refs": ["obj:Li01_dock"], "confirm": true }""");
        Assert.Null(view.Selection);
        Assert.Null(session.Get(Dock));

        Ok(host, "undo");
        Assert.Equal(new FakeSceneItem(Dock), view.Selection);
        Assert.Equal([(Dock, "Li01", true)], view.Shown);
    }

    /// <summary>A fault of follow mode comes after the commit or the undo. So the call keeps its result: the agent gets
    /// the change, and the Console gets the fault as an Error entry (review finding of MCP1-2, step 8).</summary>
    [Fact]
    public void AFaultOfFollowModeKeepsTheResultOfTheCall()
    {
        var (ws, session, editor, host) = Editor();
        using var _ = ws;
        editor.FollowView.Fails = true;

        var created = Ok(host, "scene_create_zone", Zone);
        Assert.Equal("applied", (string?)created["status"]);
        Assert.NotNull(session.Get(SceneWorkspace.Zone("Zone_test_01")));
        Ok(host, "delete_items", """{ "refs": ["zone:Zone_test_01"], "confirm": true }""");
        Ok(host, "undo");
        Assert.NotNull(session.Get(SceneWorkspace.Zone("Zone_test_01")));

        var entries = editor.Log.Entries.Where(e => e.Source == AgentController.Source).ToArray();
        Assert.Equal(["Create Zone_test_01.", $"{EditorAgentHost.ShowFailedText} The test Scene fails.",
                "Delete Zone_test_01.", "Undo Agent: Delete Zone_test_01.", $"{EditorAgentHost.ShowFailedText} The test Scene fails."],
            entries.Select(e => e.Message));
        Assert.Equal(2, entries.Count(e => e.Severity == OpenLancer.Editor.Logs.ConsoleSeverity.Error));
    }

    /// <summary>An undo of the user of an agent delete finds the first item of the delete, so the Scene selects it again
    /// (decision D249). This works also with follow mode off, because the user asked for the undo. Before the undo and
    /// after the redo, no undone entry is an agent delete.</summary>
    [Fact]
    public void AnUndoOfTheUserFindsTheItemOfAnAgentDelete()
    {
        var (ws, session, editor, host) = Editor();
        using var _ = ws;
        editor.Follow.Set(false);

        Ok(host, "delete_items", """{ "refs": ["obj:Li01_dock"], "confirm": true }""");
        Assert.Null(editor.Follow.DeletedItem());
        session.Undo();

        Assert.Equal(Dock, editor.Follow.DeletedItem());
        Assert.Empty(editor.FollowView.Shown);
        session.Redo();
        Assert.Null(editor.Follow.DeletedItem());
    }

    /// <summary>A rename keeps the selection: a selected section gets its new reference.</summary>
    [Fact]
    public void ARenameKeepsTheSelection()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        var view = editor.FollowView;
        view.Selection = Dock;

        Ok(host, "rename_item", """{ "ref": "obj:Li01_dock", "new_name": "Li01_new_dock", "confirm": true }""");

        var renamed = SceneWorkspace.Object("Li01_new_dock");
        Assert.Equal(renamed, view.Selection);
        Assert.Equal([(renamed, "Li01", false)], view.Shown);
    }

    /// <summary>A selection or a camera input of the user stops follow mode. A selection of the agent comes in the session
    /// part of its call, before the panels draw, so it is not a change of the frame. The setting keeps its value, and a
    /// click on the check box turns follow mode on again.</summary>
    [Fact]
    public void ASelectionOfTheUserStopsFollowModeAndASelectionOfTheAgentDoesNot()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        var follow = editor.Follow;
        var view = editor.FollowView;

        // select_items of the agent changes the selection in the session part. The panels then draw without a change.
        Ok(host, "select_items", """{ "refs": ["obj:Li01_dock"] }""");
        view.Selection = Dock;
        follow.Watch(Frame(Dock, Dock, input: true));
        Assert.True(follow.On);
        // The Scene selects the item of a pending section in a frame without input.
        follow.Watch(Frame(Dock, new FakeSceneItem(Dock), input: false));
        Assert.True(follow.On);

        follow.Watch(Frame(Dock, Hole, input: true));
        Assert.False(follow.On);
        Assert.True(editor.Settings.FollowAgent);

        follow.Set(true);
        Assert.True(follow.On);
        follow.Watch(Frame(Hole, Hole, input: false) with { CameraAfter = (Vector3.One, Quaternion.Identity, 1) });
        Assert.False(follow.On);
        follow.Set(false);
        Assert.False(editor.Settings.FollowAgent);
    }

    /// <summary>A frame of the panels with a selection before and after them, and a camera that does not move.</summary>
    private static FollowFrame Frame(object? before, object? after, bool input) =>
        new(before, after, (Vector3.Zero, Quaternion.Identity, 1), (Vector3.Zero, Quaternion.Identity, 1), input);

    /// <summary>A change of the position, the orientation or the fly speed of the Scene camera in the panels is a camera
    /// input of the user. This is also true without a click in the frame, for example for a key that flies the camera.
    /// The same pose is not a camera input.</summary>
    [Fact]
    public void EachChangeOfTheCameraPoseIsACameraInputOfTheUser()
    {
        var still = Frame(Dock, Dock, input: false);
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.1f);

        Assert.False(still.UserActed);
        Assert.False(Frame(Dock, Dock, input: true).UserActed);
        Assert.True((still with { CameraAfter = (Vector3.UnitX, Quaternion.Identity, 1) }).UserActed);
        Assert.True((still with { CameraAfter = (Vector3.Zero, turned, 1) }).UserActed);
        Assert.True((still with { CameraAfter = (Vector3.Zero, Quaternion.Identity, 2) }).UserActed);
        // A pan or a zoom of the mission graph is a view input of the user too (final finding 10 of MCP1-3).
        Assert.True((still with { GraphMoved = true }).UserActed);
    }

    /// <summary>With follow mode off, an agent create changes nothing of the view and the selection (decision
    /// D720).</summary>
    [Fact]
    public void WithFollowModeOffAnAgentCreateChangesNothing()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        editor.Follow.Set(false);
        var view = editor.FollowView;
        view.Selection = new FakeSceneItem(Hole);

        Ok(host, "scene_create_zone", Zone);
        Ok(host, "set_fields", """{ "ref": "obj:Li01_dock", "fields": { "pos": [1, 2, 3] } }""");

        Assert.Empty(view.Shown);
        Assert.Equal(new FakeSceneItem(Hole), view.Selection);
    }

    /// <summary>With follow mode off, an agent delete of the selected item leaves no selection of a section that is
    /// gone, as after an undo. An agent undo selects nothing.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithFollowModeOffAnAgentDeleteOfTheSelectedItemLeavesNoStaleSelection(bool sceneItem)
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        editor.Follow.Set(false);
        var view = editor.FollowView;
        view.Selection = sceneItem ? new FakeSceneItem(Dock) : Dock;

        Ok(host, "delete_items", """{ "refs": ["obj:Li01_dock"], "confirm": true }""");
        Assert.Null(view.Selection);

        Ok(host, "undo");
        Assert.Null(view.Selection);
        Assert.Empty(view.Shown);
    }

    /// <summary>With follow mode off, an agent delete of another item keeps the selection, and an agent rename of the
    /// selected section keeps it under the new reference.</summary>
    [Fact]
    public void WithFollowModeOffTheSelectionOfAnotherItemStays()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        editor.Follow.Set(false);
        var view = editor.FollowView;
        view.Selection = Dock;

        Ok(host, "delete_items", """{ "refs": ["zone:Zone_hole"], "confirm": true }""");
        Assert.Equal(Dock, view.Selection);
        Ok(host, "rename_item", """{ "ref": "obj:Li01_dock", "new_name": "Li01_new_dock", "confirm": true }""");

        Assert.Equal(SceneWorkspace.Object("Li01_new_dock"), view.Selection);
        Assert.Empty(view.Shown);
    }

    /// <summary>An item of the Scene keeps its old section until the Scene applies the rename, and the Scene keeps the
    /// item. So a rename of the selected item of the Scene does not clear the selection.</summary>
    [Fact]
    public void ARenameOfTheSelectedItemOfTheSceneKeepsTheItem()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        editor.Follow.Set(false);
        var view = editor.FollowView;
        view.Selection = new FakeSceneItem(Dock);

        Ok(host, "rename_item", """{ "ref": "obj:Li01_dock", "new_name": "Li01_new_dock", "confirm": true }""");

        Assert.Equal(new FakeSceneItem(Dock), view.Selection);
    }

    /// <summary>A write of a prop group changes an asset and no entry of the history. So its save and its delete keep the
    /// selection and the view, as an asset of the Unity Project window does.</summary>
    [Fact]
    public void AWriteOfAPropGroupKeepsTheSelection()
    {
        var (ws, _, editor, host) = Editor(GroupWorkspace.Create());
        using var _ = ws;
        var view = editor.FollowView;
        var selected = new FakeSceneItem(SceneWorkspace.Object("Li01_14"));
        view.Selection = selected;

        Ok(host, "prop_group_save", """{ "refs": ["obj:Li01_14"], "nickname": "trio", "confirm": true }""");
        Ok(host, "prop_group_delete", """{ "group": "group:trio", "confirm": true }""");

        Assert.Equal(selected, view.Selection);
        Assert.Empty(view.Shown);
        Assert.Equal(["Save prop group trio.", "Delete prop group trio."],
            editor.Log.Entries.Where(e => e.Source == AgentController.Source).Select(e => e.Message));
    }

    /// <summary>A system that the Scene cannot show, for example while the game data loads, gives the Inspector the
    /// new item.</summary>
    [Fact]
    public void AnItemThatTheSceneCannotShowGoesToTheInspector()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        editor.FollowView.CanShow = false;

        Ok(host, "scene_create_zone", Zone);

        Assert.Equal(SceneWorkspace.Zone("Zone_test_01"), editor.FollowView.Selection);
    }

    /// <summary>
    /// The Scene opens a new system only after the save and the reload of the game data. So an agent edit in a new system
    /// shows the save card of the Scene and selects the <c>[system]</c> of the system. A create in the system and a change
    /// of its sun do the same, also when the user selected another item. A system of the loaded game data still shows its
    /// item in the Scene.
    /// </summary>
    [Fact]
    public void AnAgentEditInANewSystemShowsTheSaveCardAndSelectsItsSystem()
    {
        var (ws, _, editor, host) = Editor(NewSystemWorkspace.Create());
        using var _ = ws;
        var view = editor.FollowView;
        view.NewSystems.Add("Av01");
        var entry = NewSystemWorkspace.System("Av01");

        Ok(host, "system_create", """{ "nickname": "Av01", "name": "Avalon", "like": "Li02", "map_pos": [4, 5] }""");

        Assert.Equal(["Av01"], view.SaveCards);
        Assert.Equal(entry, view.Selection);
        Assert.Empty(view.Shown);

        view.Selection = new FakeSceneItem(Hole);
        Ok(host, "scene_create_zone",
            """{ "system": "Av01", "shape": "sphere", "position": [0, 0, 0], "nickname": "Zone_av01_test" }""");
        Assert.Equal(entry, view.Selection);
        view.Selection = new FakeSceneItem(Hole);
        Ok(host, "set_fields", """{ "ref": "obj:Av01_sun", "fields": { "pos": [1, 2, 3] } }""");
        Assert.Equal(entry, view.Selection);
        Assert.Equal(["Av01", "Av01", "Av01"], view.SaveCards);

        Ok(host, "set_fields", """{ "ref": "obj:Li01_dock", "fields": { "pos": [1, 2, 3] } }""");
        Assert.Equal([(Dock, "Li01", false)], view.Shown);
        Assert.Equal(3, view.SaveCards.Count);
    }

    /// <summary>With follow mode off, an agent edit in a new system shows no save card and keeps the selection.</summary>
    [Fact]
    public void WithFollowModeOffAnEditInANewSystemShowsNoSaveCard()
    {
        var (ws, _, editor, host) = Editor(NewSystemWorkspace.Create());
        using var _ = ws;
        editor.Follow.Set(false);
        var view = editor.FollowView;
        view.NewSystems.Add("Av01");
        view.Selection = new FakeSceneItem(Hole);

        Ok(host, "system_create", """{ "nickname": "Av01", "name": "Avalon", "like": "Li02", "map_pos": [4, 5] }""");

        Assert.Empty(view.SaveCards);
        Assert.Equal(new FakeSceneItem(Hole), view.Selection);
    }

    /// <summary>A preview, a question and a refused edit change nothing of the view. Only the refusal adds a Console
    /// entry.</summary>
    [Fact]
    public void APreviewAQuestionAndARefusalChangeNothingOfTheView()
    {
        var (ws, _, editor, host) = Editor();
        using var _ = ws;
        var view = editor.FollowView;
        view.Selection = new FakeSceneItem(Hole);

        Ok(host, "scene_create_zone", Zone.Replace("}", ", \"preview\": true }"));
        Error(host, "delete_items", """{ "refs": ["obj:Li01_01"] }""");
        var refused = Error(host, "set_fields", """{ "ref": "obj:none", "fields": { "pos": [1, 2, 3] } }""");

        Assert.Empty(view.Shown);
        Assert.Equal(new FakeSceneItem(Hole), view.Selection);
        Assert.True(editor.Follow.On);
        Assert.Equal($"set_fields: {refused.Message}",
            Assert.Single(editor.Log.Entries, e => e.Source == AgentController.Source).Message);
    }

    // ---- Mission edits (step 2 of MCP1-3) ----

    /// <summary>The install path of the test script as JSON text.</summary>
    private static readonly string S = MissionEdits.Script.Replace(@"\", @"\\");

    private static readonly string AddTrigger = $$"""
        { "kind": "add_trigger", "script": "msn:{{S}}", "nickname": "ol_agent",
          "condition": { "key": "Cnd_Timer", "values": { "seconds": 2 } },
          "actions": [ { "key": "Act_ActTrig", "values": { "trigger": "ol_end" } } ] }
        """;

    private static readonly string Wait9 =
        $$"""{ "kind": "set_condition_value", "trigger": "trg:{{S}}#ol_wave", "name": "seconds", "value": 9 }""";

    private static readonly string RemoveEnd = $$"""{ "kind": "remove_trigger", "trigger": "trg:{{S}}#ol_end" }""";

    private static readonly string Added = $"trg:{MissionEdits.Script}#ol_agent";

    /// <summary>A selected item of the Mission tab that the edits of the tests keep.</summary>
    private static readonly FakeMissionItem Start = new($"trg:{MissionEdits.Script}#ol_start");

    /// <summary>The editor host of a session of the mission test profile.</summary>
    private static (MissionEdits M, FakeAgentEditor Editor, EditorAgentHost Host) Missions()
    {
        var m = MissionEdits.Create();
        var editor = new FakeAgentEditor { Edits = m.Session };
        return (m, editor, new EditorAgentHost(editor));
    }

    private static string MissionEdit(string command, bool confirm = false) =>
        $$"""{ "commands": [ {{command}} ]{{(confirm ? ", \"confirm\": true" : "")}} }""";

    /// <summary>An agent create of a trigger opens its script in the Mission tab and selects the new trigger, as a create
    /// of the user selects the new item (decision D249). The Scene does not change.</summary>
    [Fact]
    public void AnAgentMissionCreateOpensTheMissionTabAndSelectsTheNewTrigger()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        var view = editor.FollowView;
        view.Selection = Start;

        Ok(host, "mission_edit", MissionEdit(AddTrigger));

        var (script, reference, select) = Assert.Single(view.MissionShown);
        Assert.True(OpenLancer.Data.IO.VfsPath.Comparer.Equals(MissionEdits.Script, script));
        Assert.Equal((Added, true), (reference, select));
        Assert.Equal(new FakeMissionItem(Added), view.Selection);
        Assert.Empty(view.Shown);
    }

    /// <summary>A change of a line frames its trigger in the Mission tab and keeps the selection. So does a change of
    /// another section of the script, for example a mission ship.</summary>
    [Fact]
    public void AMissionChangeFramesTheItemAndKeepsTheSelection()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        var view = editor.FollowView;
        view.Selection = Start;

        Ok(host, "mission_edit", MissionEdit(Wait9));
        Ok(host, "mission_edit", MissionEdit($$"""
            { "kind": "set_item_key", "item": "sec:{{S}}#MsnShip/ol_ship_1", "key": "npc",
              "lines": [ { "key": "npc", "texts": [ "ol_npc_shared" ] } ] }
            """));

        Assert.Equal([($"line:{MissionEdits.Script}#Trigger/ol_wave/2", false), ($"sec:{MissionEdits.Script}#MsnShip/ol_ship_1", false)],
            view.MissionShown.Select(s => (s.Reference, s.Select)));
        Assert.Equal(Start, view.Selection);
    }

    /// <summary>A rename of a trigger frames it under its new name and keeps the selection.</summary>
    [Fact]
    public void AMissionRenameKeepsTheSelection()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        var view = editor.FollowView;
        view.Selection = Start;

        Ok(host, "mission_edit", MissionEdit($$"""{ "kind": "rename_trigger", "trigger": "trg:{{S}}#ol_wave", "new_name": "ol_wave_2" }"""));

        Assert.Equal(($"trg:{MissionEdits.Script}#ol_wave_2", false), (view.MissionShown[0].Reference, view.MissionShown[0].Select));
        Assert.Equal(Start, view.Selection);
    }

    /// <summary>An agent delete of a trigger clears the selection. An undo of the agent then selects the trigger again in
    /// the Mission tab.</summary>
    [Fact]
    public void AMissionDeleteClearsTheSelectionAndAnAgentUndoSelectsTheTriggerAgain()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        var view = editor.FollowView;
        view.Selection = new FakeMissionItem($"trg:{MissionEdits.Script}#ol_end");

        Ok(host, "mission_edit", MissionEdit(RemoveEnd, confirm: true));
        Assert.Null(view.Selection);

        Ok(host, "undo");
        var end = $"trg:{MissionEdits.Script}#ol_end";
        Assert.Equal([(end, true)], view.MissionShown.Select(s => (s.Reference, s.Select)));
        Assert.Equal(new FakeMissionItem(end), view.Selection);
    }

    /// <summary>An undo of the user of an agent delete of a trigger gives the Scene no item to select. The undo of a
    /// mission edit of the user keeps the selection of the Mission tab, so the undo of an agent mission edit does
    /// too.</summary>
    [Fact]
    public void AnUndoOfTheUserOfAnAgentMissionDeleteGivesTheSceneNoItem()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        editor.Follow.Set(false);

        Ok(host, "mission_edit", MissionEdit(RemoveEnd, confirm: true));
        m.Session.Undo();

        Assert.NotNull(m.Session.Get(new SectionRef(MissionEdits.Script, new SectionIdentity("Trigger", "ol_end"))));
        Assert.Null(editor.Follow.DeletedItem());
    }

    /// <summary>With follow mode off, an agent mission edit changes nothing of the view and the selection.</summary>
    [Fact]
    public void WithFollowModeOffAMissionEditChangesNothing()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        editor.Follow.Set(false);
        var view = editor.FollowView;
        view.Selection = Start;

        Ok(host, "mission_edit", MissionEdit(AddTrigger));
        Ok(host, "mission_edit", MissionEdit(Wait9));

        Assert.Empty(view.MissionShown);
        Assert.Empty(view.Shown);
        Assert.Equal(Start, view.Selection);
    }

    /// <summary>Follow mode does not leave prefab mode, as Unity keeps prefab mode open when the scene changes. An agent
    /// mission edit then shows only in the Console: no view changes, and a create, a delete and an undo keep the
    /// selection of prefab mode. Follow mode stays on.</summary>
    [Fact]
    public void InPrefabModeAMissionEditShowsOnlyInTheConsole()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        var view = editor.FollowView;
        view.InPrefabMode = true;
        var template = new FakeMissionItem("trg:prefab:mod:ol_gate#ol_open");
        view.Selection = template;

        Ok(host, "mission_edit", MissionEdit(AddTrigger));
        Ok(host, "mission_edit", MissionEdit(Wait9));
        Ok(host, "mission_edit", MissionEdit(RemoveEnd, confirm: true));
        Ok(host, "undo");

        Assert.Empty(view.MissionShown);
        Assert.Empty(view.Shown);
        Assert.Equal(template, view.Selection);
        Assert.True(editor.Follow.On);
        Assert.Equal(4, editor.Log.Entries.Count(e => e.Source == AgentController.Source));
    }

    /// <summary>
    /// A selected line of a trigger keeps its line when an agent edit moves its row, as at a row move of the user
    /// (section 8.10 of the M6b design). This is also true with follow mode off, because the selection stays on the same
    /// line. A selection of another line of the trigger does not change.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASelectedLineKeepsItsLineWhenAnAgentEditMovesItsRow(bool follow)
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        editor.Follow.Set(follow);
        var view = editor.FollowView;
        var wave = new SectionRef(MissionEdits.Script, new SectionIdentity("Trigger", "ol_wave"));
        string Reorder(int row, int before) =>
            $$"""{ "kind": "reorder_action", "row": { "ref": "line:{{S}}#Trigger/ol_wave/{{row}}" }, "before": {{before}} }""";
        view.Selection = new MissionRef(MissionEdits.Script, MissionItemKind.Row, wave, Row: 5);

        Ok(host, "mission_edit", MissionEdit(Reorder(5, 3)));
        var moved = view.Selection;
        view.Selection = new MissionRef(MissionEdits.Script, MissionItemKind.Row, wave, Row: 2);
        Ok(host, "mission_edit", MissionEdit(Reorder(3, 5)));

        Assert.Equal(new MissionRef(MissionEdits.Script, MissionItemKind.Row, wave, Row: 3), moved);
        Assert.Equal(new MissionRef(MissionEdits.Script, MissionItemKind.Row, wave, Row: 2), view.Selection);
    }

    /// <summary>A selected line between the old and the new place of a moved line moves one row too. A call with more
    /// requests gives the net move of each line, so the selection follows its line over all requests (final finding
    /// 1 of MCP1-3).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASelectedLineFollowsTheNetMoveOfItsRow(bool follow)
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        editor.Follow.Set(follow);
        var view = editor.FollowView;
        var wave = new SectionRef(MissionEdits.Script, new SectionIdentity("Trigger", "ol_wave"));
        MissionRef Row(int row) => new(MissionEdits.Script, MissionItemKind.Row, wave, Row: row);
        string Line(int row) => $"line:{S}#Trigger/ol_wave/{row}";
        string AddBefore3(string target) => $$"""
            { "tool": "mission_add_action", "arguments": { "trigger": "trg:{{S}}#ol_wave",
              "action": { "key": "Act_ActTrig", "values": { "trigger": "{{target}}" } }, "before": "{{Line(3)}}" } }
            """;

        // Line 3 (Act_SpawnShip) is between the old and the new place of line 5, so it moves to row 4.
        view.Selection = Row(3);
        var reorder = Ok(host, "mission_move_action", $$"""{ "line": "{{Line(5)}}", "before": "{{Line(3)}}" }""");
        Assert.Equal(Row(4), view.Selection);
        Assert.Equal("Act_SpawnShip = ol_ship_1", m.Lines("ol_wave")[4]);
        Assert.Equal([(3, 4), (4, 5), (5, 3)],
            reorder["row_moves"]!.AsArray().Select(r => ((int)r!["from"]!, (int)r["to"]!)));

        // Two steps insert a line before row 3 each. The line of row 3 before the call is at row 5 after it.
        m.Session.Undo();
        view.Selection = Row(3);
        var batch = Ok(host, "edit_batch", $$"""{ "steps": [ {{AddBefore3("ol_end")}}, {{AddBefore3("ol_start")}} ] }""");
        // With follow mode on, the agent add selects the new line, as an add of the user does.
        if (!follow)
            Assert.Equal(Row(5), view.Selection);
        Assert.Equal("Act_SpawnShip = ol_ship_1", m.Lines("ol_wave")[5]);
        // Each step gives the net moves of its own request. The second step starts after the first insert.
        Assert.Equal([(3, 4), (4, 5), (5, 6), (6, 7)],
            batch["steps"]![1]!["row_moves"]!.AsArray().Select(r => ((int)r!["from"]!, (int)r["to"]!)));
    }

    /// <summary>
    /// In prefab mode, an agent edit of the ship build file of a script shows only in the Console too. The ship build
    /// file is a mission file, but not a script. So a change, a delete and an agent undo of an <c>[NPCShipArch]</c> keep
    /// the selection of prefab mode. An undo of the user of the delete gives the Scene no item, as for a script.
    /// </summary>
    [Fact]
    public void InPrefabModeAnEditOfAShipBuildFileShowsOnlyInTheConsole()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        var view = editor.FollowView;
        view.InPrefabMode = true;
        var template = new FakeMissionItem("trg:prefab:mod:ol_gate#ol_open");
        view.Selection = template;
        var build = $"sec:{MissionEdits.Ships.Replace(@"\", @"\\")}#NPCShipArch/ol_build_1";

        Ok(host, "mission_edit", MissionEdit($$"""
            { "kind": "set_item_key", "item": "{{build}}", "key": "level", "lines": [ { "key": "level", "texts": [ "d6" ] } ] }
            """));
        Assert.Equal(template, view.Selection);
        Ok(host, "mission_edit", MissionEdit($$"""{ "kind": "remove_section", "section": "{{build}}" }""", confirm: true));
        Assert.Equal(template, view.Selection);
        Ok(host, "undo");

        Assert.Equal(template, view.Selection);
        Assert.Empty(view.MissionShown);
        Assert.Empty(view.Shown);
        Assert.Null(editor.Follow.DeletedItem());
    }

    /// <summary>A trigger that the Mission tab cannot show, for example before the mission run reads its script, shows
    /// in the Inspector. A section of the ship build file of a script is not an item of the Mission tab, so it shows in
    /// the Inspector too.</summary>
    [Fact]
    public void AMissionItemThatTheMissionTabCannotShowGoesToTheInspector()
    {
        var (m, editor, host) = Missions();
        using var _ = m;
        var view = editor.FollowView;
        view.CanShowMission = false;

        Ok(host, "mission_edit", MissionEdit(AddTrigger));
        Assert.Equal(new SectionRef(MissionEdits.Script, new SectionIdentity("Trigger", "ol_agent")), view.Selection);

        view.CanShowMission = true;
        Ok(host, "mission_edit", MissionEdit($$"""
            { "kind": "set_item_key", "item": "sec:{{MissionEdits.Ships.Replace(@"\", @"\\")}}#NPCShipArch/ol_build_1",
              "key": "level", "lines": [ { "key": "level", "texts": [ "d6" ] } ] }
            """));
        Assert.Empty(view.MissionShown);
        Assert.Equal(new SectionRef(MissionEdits.Ships, new SectionIdentity("NPCShipArch", "ol_build_1")), view.Selection);
    }

    /// <summary>The editor host of a session with the cutscene script of <see cref="ThnSessions"/>.</summary>
    private static (TestWorkspace Ws, EditSession Session, FakeAgentEditor Editor, EditorAgentHost Host) Cutscenes()
    {
        var ws = ThnSessions.Workspace();
        var session = ws.Session("act");
        var editor = new FakeAgentEditor { Edits = session };
        return (ws, session, editor, new EditorAgentHost(editor));
    }

    private const string Script = "thn:" + ThnSessions.ScriptPath;

    /// <summary>An agent add in a cutscene opens the script in the Cutscene tab and selects the new element, as an add of
    /// the user selects the new event (decision D249). A new script opens and gets the selection. The Scene and the
    /// Mission tab do not change.</summary>
    [Fact]
    public void AnAgentAddInACutsceneOpensTheScriptAndSelectsTheNewElement()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var view = editor.FollowView;
        view.Selection = ThnSessions.Event(session, 0);

        Ok(host, "cutscene_add_event", $$"""{ "cutscene": {{Json(Script)}}, "type": "START_PSYS", "time": 1.5, "targets": ["Fx"] }""");
        var added = ThnSessions.Event(session, ThnSessions.W(session).Events.Count - 1);
        Assert.Equal([(ThnSessions.ScriptPath, (object?)added, true)], view.CutsceneShown);
        Assert.Equal(added, view.Selection);

        Ok(host, "cutscene_create", """{ "name": "my_intro" }""");
        var created = Assert.Single(session.NewCutscenes);
        Assert.Equal((created, (object?)null, true), view.CutsceneShown[^1]);
        Assert.Equal(new CutsceneRoot(created), view.Selection);
        Assert.Empty(view.Shown);
        Assert.Empty(view.MissionShown);
    }

    /// <summary>An agent copy of two events selects the two copies, as Duplicate in the Timeline does
    /// (<see cref="CutsceneWorkspace.SelectionAfter"/>). The select of the result names only the last copy.</summary>
    [Fact]
    public void ACopyOfTwoEventsInACutsceneSelectsTheTwoCopies()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var view = editor.FollowView;

        var result = Ok(host, "duplicate_items",
            $$"""{ "refs": [{{Json(Script + "#event/3")}}, {{Json(Script + "#event/4")}}], "time_offset": 1 }""");

        Assert.Equal([Script + "#event/6", Script + "#event/7"], AgentEditToolTests.Texts(result["adds"]));
        Assert.Equal(Script + "#event/7", (string?)result["select"]);
        var copies = new ThnEventSet(ThnSessions.ScriptPath,
            [ThnSessions.Event(session, 6).Id, ThnSessions.Event(session, 7).Id]);
        Assert.Equal([(ThnSessions.ScriptPath, (object?)copies, true)], view.CutsceneShown);
        Assert.Equal(copies, view.Selection);
    }

    /// <summary>
    /// A batch of adds in a cutscene selects as the Timeline does after an add: the new events, else the last new entity.
    /// A batch that adds an entity and then an event selects the event. A batch that makes a script and adds an entity to
    /// it selects the entity, not the script, as the select of the result does.
    /// </summary>
    [Fact]
    public void ABatchOfAddsInACutsceneSelectsTheNewEventsElseTheLastNewEntity()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var view = editor.FollowView;

        Ok(host, "edit_batch", $$"""
            { "steps": [
                { "tool": "cutscene_add_entity", "arguments": { "cutscene": {{Json(Script)}}, "type": "CAMERA", "name": "my_cam_2" } },
                { "tool": "cutscene_add_event", "arguments": { "cutscene": {{Json(Script)}}, "type": "START_PSYS", "time": 1.5, "targets": ["Fx"] } }
            ] }
            """);
        var ev = ThnSessions.Event(session, 6);
        Assert.Equal((ThnSessions.ScriptPath, (object?)ev, true), view.CutsceneShown[^1]);
        Assert.Equal(ev, view.Selection);

        const string newPath = @"DATA\MODS\act\CUTSCENES\my_intro.thn";
        var made = Ok(host, "edit_batch", $$"""
            { "steps": [
                { "tool": "cutscene_create", "arguments": { "name": "my_intro" } },
                { "tool": "cutscene_add_entity", "arguments": { "cutscene": {{Json("thn:" + newPath)}}, "type": "MARKER", "name": "my_mark" } }
            ] }
            """);
        Assert.Equal($"thn:{newPath}#entity/my_mark", (string?)made["select"]);
        var created = Assert.Single(session.NewCutscenes);
        var entity = new ThnRef(created, ThnElementKind.Entity,
            session.Cutscene(created)!.Entities.Single(e => ThnScriptModel.NameOf(e.Table) == "my_mark").Id);
        Assert.Equal((created, (object?)entity, true), view.CutsceneShown[^1]);
        Assert.Equal(entity, view.Selection);
    }

    /// <summary>An agent change or rename in a cutscene opens the script and keeps the selection, as a change in the
    /// Scene does. A rename keeps the element, because an element keeps its id.</summary>
    [Fact]
    public void AChangeOrARenameInACutsceneOpensTheScriptAndKeepsTheSelection()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var view = editor.FollowView;
        var selected = ThnSessions.Entity(session, "Fx");
        view.Selection = selected;

        Ok(host, "set_fields", $$"""{ "ref": {{Json(Script + "#event/1")}}, "fields": { "props.duration": 4 } }""");
        Ok(host, "rename_item", $$"""{ "ref": {{Json(Script + "#entity/Fx")}}, "new_name": "Fx_new", "confirm": true }""");

        Assert.Equal([(ThnSessions.ScriptPath, (object?)ThnSessions.Event(session, 1), false),
            (ThnSessions.ScriptPath, (object?)ThnSessions.Entity(session, "Fx_new"), false)], view.CutsceneShown);
        Assert.Equal(selected, view.Selection);
        Assert.Equal(selected, ThnSessions.Entity(session, "Fx_new"));
    }

    /// <summary>An agent delete in a cutscene opens the script and selects the cutscene, as a delete of the user in the
    /// Timeline does. An undo of the agent then selects the deleted event again (decision D249). The reference of the
    /// delete gives the index before the call, so the undo finds the same event.</summary>
    [Fact]
    public void ADeleteInACutsceneSelectsTheCutsceneAndAnAgentUndoSelectsTheEventAgain()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var view = editor.FollowView;
        view.Selection = ThnSessions.Event(session, 2);

        Ok(host, "delete_items", $$"""{ "refs": [{{Json(Script + "#event/2")}}] }""");
        Assert.Equal((ThnSessions.ScriptPath, (object?)null, true), view.CutsceneShown[^1]);
        Assert.Equal(new CutsceneRoot(ThnSessions.ScriptPath), view.Selection);

        Ok(host, "undo");
        var restored = ThnSessions.Event(session, 2);
        Assert.Equal((ThnSessions.ScriptPath, (object?)restored, true), view.CutsceneShown[^1]);
        Assert.Equal(restored, view.Selection);
    }

    /// <summary>Two agent deletes of events have one label, "Agent: Delete event". Follow mode keeps each delete by its
    /// entry of the history, so each agent undo selects the event of its own delete again: first event 2, then event
    /// 5.</summary>
    [Fact]
    public void TwoAgentDeletesWithOneLabelEachSelectTheirEventAtTheUndo()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var view = editor.FollowView;

        Ok(host, "delete_items", $$"""{ "refs": [{{Json(Script + "#event/5")}}] }""");
        Ok(host, "delete_items", $$"""{ "refs": [{{Json(Script + "#event/2")}}] }""");
        Assert.Equal("Agent: Delete event", session.UndoLabel);

        Ok(host, "undo");
        Assert.Equal(ThnSessions.Event(session, 2), view.Selection);
        Ok(host, "undo");
        Assert.Equal(ThnSessions.Event(session, 5), view.Selection);
        Assert.Equal((ThnSessions.ScriptPath, (object?)ThnSessions.Event(session, 5), true), view.CutsceneShown[^1]);
    }

    /// <summary>When the Cutscene tab cannot open the script, for example while the game data loads, a delete clears the
    /// selection, and an add changes nothing of the view.</summary>
    [Fact]
    public void ACutsceneThatTheTabCannotOpenChangesNoView()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var view = editor.FollowView;
        view.CanShowCutscene = false;
        var selected = ThnSessions.Event(session, 0);
        view.Selection = selected;

        Ok(host, "cutscene_add_event", $$"""{ "cutscene": {{Json(Script)}}, "type": "START_PSYS", "time": 1.5, "targets": ["Fx"] }""");
        Assert.Equal(selected, view.Selection);
        Ok(host, "delete_items", $$"""{ "refs": [{{Json(Script + "#event/2")}}] }""");

        Assert.Null(view.Selection);
        Assert.Empty(view.CutsceneShown);
        Assert.Empty(view.Shown);
    }

    /// <summary>With follow mode off, an agent edit of a cutscene changes nothing of the view and the selection
    /// (decision D720). An agent undo of a delete selects nothing.</summary>
    [Fact]
    public void WithFollowModeOffACutsceneEditChangesNothing()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        editor.Follow.Set(false);
        var view = editor.FollowView;
        var selected = ThnSessions.Event(session, 0);
        view.Selection = selected;

        Ok(host, "cutscene_add_event", $$"""{ "cutscene": {{Json(Script)}}, "type": "START_PSYS", "time": 1.5, "targets": ["Fx"] }""");
        Ok(host, "cutscene_set_duration", $$"""{ "cutscene": {{Json(Script)}}, "seconds": 12 }""");
        Ok(host, "delete_items", $$"""{ "refs": [{{Json(Script + "#event/2")}}] }""");
        Ok(host, "undo");

        Assert.Empty(view.CutsceneShown);
        Assert.Equal(selected, view.Selection);
    }

    /// <summary>The editor host over the voices workspace with tone files in its import folder. The fake Database has
    /// the rows of the category "Voices" of the session.</summary>
    private static (TestWorkspace Ws, EditSession Session, FakeAgentEditor Editor, EditorAgentHost Host) Voices()
    {
        var ws = AgentVoiceToolTests.Workspace();
        AgentVoiceToolTests.WriteImportFiles(ws);
        return Editor(ws);
    }

    private static SectionRef SectionOf(EditSession session, string reference) =>
        ItemRefs.ResolveSection(session, ItemRefs.Parse(reference));

    /// <summary>An agent create of a voice and of a comm line shows the new item in the Database category "Voices" and
    /// selects it, so the Inspector shows its page (section F.1 of the dialogue design). The other views do not
    /// change.</summary>
    [Fact]
    public void AnAgentVoiceOrCommLineShowsInTheDatabaseAndGetsTheSelection()
    {
        var (ws, session, editor, host) = Voices();
        using var _ = ws;
        var view = editor.FollowView;

        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        var voice = SectionOf(session, "voice:act_vane");
        Assert.Equal([voice], view.DatabaseShown);
        Assert.Equal(voice, view.Selection);

        Ok(host, "voice_add_line", """{ "voice": "act_vane", "line": "act_vane_01", "audio_file": "vane_01.wav" }""");
        var line = SectionOf(session, "comm:act_vane/act_vane_01");
        Assert.Equal("Sound", line.Id.Type);
        Assert.Equal([voice, line], view.DatabaseShown);
        Assert.Equal(line, view.Selection);
        Assert.Empty(view.Shown);
        Assert.Empty(view.MissionShown);
        Assert.Empty(view.CutsceneShown);
    }

    /// <summary>A rename of a voice shows the voice with its new name in the Database and keeps it selected. An agent
    /// delete clears the selection, and the agent undo of the delete shows the voice in the Database again.</summary>
    [Fact]
    public void ARenameAndTheUndoOfADeleteShowTheVoiceInTheDatabase()
    {
        var (ws, session, editor, host) = Voices();
        using var _ = ws;
        var view = editor.FollowView;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");

        Ok(host, "rename_item", """{ "ref": "voice:act_vane", "new_name": "act_wren" }""");
        var renamed = SectionOf(session, "voice:act_wren");
        Assert.Equal(renamed, view.DatabaseShown[^1]);
        Assert.Equal(renamed, view.Selection);

        Ok(host, "delete_items", """{ "refs": ["voice:act_wren"], "confirm": true }""");
        Assert.Null(view.Selection);
        Ok(host, "undo");
        Assert.Equal(renamed, view.DatabaseShown[^1]);
        Assert.Equal(renamed, view.Selection);
    }

    /// <summary>A sound has no row in the Database, so it shows only in the Inspector. Without the game data, the
    /// Database shows no row, and a new voice shows only in the Inspector too. With follow mode off, an agent voice
    /// changes nothing of the view.</summary>
    [Fact]
    public void ASoundOrAVoiceWithoutTheDatabaseShowsOnlyInTheInspector()
    {
        var (ws, session, editor, host) = Voices();
        using var _ = ws;
        var view = editor.FollowView;

        Ok(host, "sound_create", """{ "nickname": "act_hello", "audio_file": "vane_01.wav" }""");
        Assert.Empty(view.DatabaseShown);
        Assert.Equal(SectionOf(session, "list:sound/act_hello"), view.Selection);

        view.CanShowDatabase = false;
        Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
        Assert.Empty(view.DatabaseShown);
        Assert.Equal(SectionOf(session, "voice:act_vane"), view.Selection);

        view.CanShowDatabase = true;
        editor.Follow.Set(false);
        view.Selection = null;
        Ok(host, "voice_create", """{ "nickname": "act_ozu" }""");
        Assert.Empty(view.DatabaseShown);
        Assert.Null(view.Selection);
    }

    /// <summary>A selection of the user in the Timeline or in the Hierarchy of a cutscene stops follow mode, as a
    /// selection in the Scene does. The selection of follow mode comes in the session part of the call, before the panels
    /// draw, so it is not a selection of the user. The camera of the Cutscene view is not the camera of the Scene, so a
    /// frame without a selection and without a move of the Scene camera does not stop follow mode.</summary>
    [Fact]
    public void ASelectionOfTheUserInACutsceneStopsFollowMode()
    {
        var (ws, session, editor, host) = Cutscenes();
        using var _ = ws;
        var follow = editor.Follow;
        var view = editor.FollowView;

        Ok(host, "cutscene_add_event", $$"""{ "cutscene": {{Json(Script)}}, "type": "START_PSYS", "time": 1.5, "targets": ["Fx"] }""");
        var added = view.Selection;
        follow.Watch(Frame(added, added, input: true));
        Assert.True(follow.On);

        follow.Watch(Frame(added, ThnSessions.Event(session, 0), input: true));
        Assert.False(follow.On);
        Assert.True(editor.Settings.FollowAgent);
    }
}
