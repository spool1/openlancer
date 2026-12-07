using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Editing.Universe;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;
using Xunit;
using static OpenLancer.Tests.AgentCalls;
using static OpenLancer.Tests.AgentEditToolTests;

namespace OpenLancer.Tests;

/// <summary>
/// The tools <c>rename_item</c>, <c>delete_items</c> and <c>duplicate_items</c> (section 7.2 of the MCP1 design). The
/// tests cover one entry with the edit origin Agent and the confirmation of a delete and a rename. They also cover the
/// limit of the items and the refusals of the plans.
/// </summary>
public sealed class AgentItemToolTests
{
    /// <summary>A system with a station that has a child, both with a position.</summary>
    private const string Outpost = """
        [Object]
        nickname = Li01_outpost
        archetype = station1
        pos = 100, 0, 0
        [Object]
        nickname = Li01_outpost_buoy
        archetype = buoy
        parent = Li01_outpost
        pos = 150, 10, 0
        [LightSource]
        nickname = Li01_lamp
        pos = 0, 0, 0
        """;

    [Fact]
    public void RenameItemRenamesAnItemOfASystemInOneAgentEntry()
    {
        var (ws, session, host) = Scene();
        using var _ = ws;
        var before = session.WorkingSection(SceneWorkspace.Object("Li01_dock"));

        var result = Ok(host, "rename_item", """{ "ref": "obj:Li01_dock", "new_name": "Li01_dock2" }""");

        Assert.Equal("Agent: Rename Li01_dock to Li01_dock2", (string?)result["undo_label"]);
        var rename = Assert.Single(result["renames"]!.AsArray())!;
        Assert.Equal(("obj:Li01_dock", "obj:Li01_dock2"), ((string?)rename["from"], (string?)rename["to"]));
        Assert.Equal("obj:Li01_dock2", (string?)result["select"]);
        Assert.NotNull(session.Get(SceneWorkspace.Object("Li01_dock2")));
        Assert.Equal(EditOrigin.Agent, session.UndoOrigin);

        session.Undo();
        Assert.Same(before, session.WorkingSection(SceneWorkspace.Object("Li01_dock")));
        Assert.Null(session.Get(SceneWorkspace.Object("Li01_dock2")));
    }

    /// <summary>A rename that warns needs confirm: true (decision D242). Its preview tells it and changes
    /// nothing.</summary>
    [Fact]
    public void ARenameThatWarnsNeedsAConfirmation()
    {
        var (ws, session, host) = Scene();
        using var _ = ws;

        var preview = Ok(host, "rename_item", """{ "ref": "obj:Li01_01", "new_name": "Li01_01b", "preview": true }""");
        var asks = Error(host, "rename_item", """{ "ref": "obj:Li01_01", "new_name": "Li01_01b" }""");
        Assert.False(session.CanUndo);
        var done = Ok(host, "rename_item", """{ "ref": "obj:Li01_01", "new_name": "Li01_01b", "confirm": true }""");

        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Equal("previewed", (string?)preview["status"]);
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.StartsWith("The edit 'Rename Li01_01 to Li01_01b' changes more than its targets.", asks.Message);
        Assert.Contains("KnowledgeMap.ini", asks.Message);
        Assert.EndsWith("Show the changes to the user and ask the user. When the user agrees, call the tool again with " +
                        "confirm: true.", asks.Message);
        Assert.Equal("applied", (string?)done["status"]);
        Assert.Equal(1, session.Revision);
    }

    [Fact]
    public void ARenameToANicknameThatAnotherItemHasGivesNameTaken()
    {
        var (ws, session, host) = Scene();
        using var _ = ws;

        var taken = Error(host, "rename_item", """{ "ref": "obj:Li01_dock", "new_name": "Li01_child" }""");

        Assert.Equal(("name_taken", "NameTaken"), (taken.Code, taken.Detail));
        Assert.Contains("Li01_child", taken.Message);
        Assert.False(session.CanUndo);
    }

    /// <summary>A data item calls the rename of the Database (review finding R4 of MCP1-2). An item that the active mod
    /// adds gets the new name with each line that names it. An item of the lower layer refuses.</summary>
    [Fact]
    public void RenameItemRenamesADataItemThatTheActiveModAdds()
    {
        using var ws = ItemWorkspace.Create();
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        session.Execute(ItemTemplates.Build(ItemTemplates.Plan(session, ItemWorkspace.Gun("gun1"), "gun2")));

        var renamed = Ok(host, "rename_item", $$"""{ "ref": {{Json(ItemRefs.Of(ItemWorkspace.Gun("gun2")))}}, "new_name": "gun3" }""");
        var lower = Error(host, "rename_item", $$"""{ "ref": {{Json(ItemRefs.Of(ItemWorkspace.Gun("gun1")))}}, "new_name": "gun9" }""");

        Assert.Equal("Agent: Rename gun2 to gun3", (string?)renamed["undo_label"]);
        Assert.Equal(ItemRefs.Of(ItemWorkspace.Gun("gun3")), (string?)renamed["renames"]![0]!["to"]);
        Assert.NotNull(session.Get(ItemWorkspace.Gun("gun3")));
        Assert.NotNull(session.Get(ItemWorkspace.Good(ItemWorkspace.WeaponGoodsPath, "gun3")));
        Assert.Equal("refused", lower.Code);
        Assert.Equal(EditOrigin.Agent, session.UndoOrigin);
    }

    /// <summary>The rename of a data item changes the equip line of a loadout of the mod. The result gives the loadout
    /// in its changes, and the rename needs no confirmation (review finding of MCP1-2, step 3).</summary>
    [Fact]
    public void ARenameOfADataItemChangesTheLoadoutLinesThatNameIt()
    {
        using var ws = ItemWorkspace.WithLoadouts("");
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        session.Execute(ItemTemplates.Build(ItemTemplates.Plan(session, ItemWorkspace.Gun("gun1"), "gun2")));
        session.Execute(EditCommand.AddSection(ItemWorkspace.LoadoutsPath, "Loadout",
        [
            ItemWorkspace.Line("nickname", new StringValue("lo_mod")),
            ItemWorkspace.Line("equip", new StringValue("gun2"), new StringValue("HpWeapon01")),
        ]));
        var loadout = ItemWorkspace.Ref(ItemWorkspace.LoadoutsPath, "Loadout", "lo_mod");

        var renamed = Ok(host, "rename_item", $$"""{ "ref": {{Json(ItemRefs.Of(ItemWorkspace.Gun("gun2")))}}, "new_name": "gun3" }""");

        Assert.Equal("applied", (string?)renamed["status"]);
        Assert.Contains(ItemRefs.Canonical(session, loadout), Texts(renamed["changes"]));
        Assert.Empty(renamed["missing"]!.AsArray());
        Assert.Empty(renamed["new_problems"]!.AsArray());
        Assert.Equal(["gun3"], ItemWorkspace.Firsts(session, loadout, "equip"));
    }

    /// <summary>A loadout line that the active mod cannot patch keeps the old nickname. The preview gives it in
    /// <c>missing</c>, and the rename needs confirm: true (section 4.0.5 of the M6b design, item 6).</summary>
    [Fact]
    public void ARenameOfADataItemAsksForTheLinesThatItCannotChange()
    {
        // Two loadouts with one nickname: a patch cannot find one of them, so the session cannot change them.
        using var ws = ItemWorkspace.WithLoadouts("""
            [Loadout]
            nickname = lo_twin
            equip = gun2

            [Loadout]
            nickname = lo_twin
            equip = gun2
            """);
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        session.Execute(ItemTemplates.Build(ItemTemplates.Plan(session, ItemWorkspace.Gun("gun1"), "gun2")));
        var gun = Json(ItemRefs.Of(ItemWorkspace.Gun("gun2")));

        var preview = Ok(host, "rename_item", $$"""{ "ref": {{gun}}, "new_name": "gun3", "preview": true }""");
        var asks = Error(host, "rename_item", $$"""{ "ref": {{gun}}, "new_name": "gun3" }""");
        var done = Ok(host, "rename_item", $$"""{ "ref": {{gun}}, "new_name": "gun3", "confirm": true }""");

        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Equal(2, preview["missing"]!.AsArray().Count);
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.Contains("show 'Missing'", asks.Message);
        Assert.Equal("applied", (string?)done["status"]);
        Assert.All(done["missing"]!.AsArray(), m => Assert.Equal("equip", (string?)m!["key"]));
        Assert.Equal(["gun2"],
            ItemWorkspace.Firsts(session, ItemWorkspace.Ref(ItemWorkspace.LoadoutsPath, "Loadout", "lo_twin"), "equip"));
    }

    /// <summary>The preview of a delete gives the cascade, the fixes and the "Missing" lines, and does not change the
    /// revision. The delete then needs confirm: true and gives one entry. One undo puts back W (section 14.3, steps 33
    /// to 35 of the MCP1 design).</summary>
    [Fact]
    public void ADeleteOfAStationWithChildrenAsksAndUndoPutsItBack()
    {
        var (ws, session, host) = Scene();
        using var _ = ws;
        var before = session.Sections(SceneWorkspace.Li01Path).Select(s => session.WorkingSection(s)).ToList();
        var plan = ScenePlans.Delete(session, [Station]);

        var preview = Ok(host, "delete_items", """{ "refs": ["obj:Li01_01"], "preview": true }""");
        var asks = Error(host, "delete_items", """{ "refs": ["obj:Li01_01"] }""");
        var done = Ok(host, "delete_items", """{ "refs": ["obj:Li01_01"], "confirm": true }""");

        Assert.Equal("0", (string?)preview["rev"]);
        Assert.True((bool)preview["needs_confirmation"]!);
        Assert.Equal(plan.Deletes.Select(d => (ItemRefs.Canonical(session, d.Section), AgentTools.Snake(d.Why.ToString()))),
            preview["deletes"]!.AsArray().Select(d => ((string)d!["ref"]!, (string)d["why"]!)));
        Assert.Contains(preview["deletes"]!.AsArray(), d => (string?)d!["ref"] == "obj:Li01_child" && (string?)d["why"] == "cascade");
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.Contains("It also removes obj:Li01_child, obj:Li01_grandchild.", asks.Message);
        Assert.StartsWith("Agent: Delete", (string?)done["undo_label"]);
        Assert.Equal(preview["deletes"]!.AsArray().Select(d => (string?)d!["ref"]),
            done["deletes"]!.AsArray().Select(d => (string?)d!["ref"]));
        Assert.Null(session.Get(SceneWorkspace.Object("Li01_grandchild")));

        session.Undo();
        Assert.Equal(before, session.Sections(SceneWorkspace.Li01Path).Select(s => session.WorkingSection(s)));
        Assert.False(session.CanUndo);
    }

    /// <summary>A rename of a Scene item also changes the mission lines that name it (decision D668). The question and
    /// the changes of the result name the mission scripts and their sections (final finding of MCP1-2).</summary>
    [Fact]
    public void TheQuestionOfARenameNamesTheMissionScriptsThatItChanges()
    {
        using var ws = SceneWorkspace.Create();
        ws.WriteBase(@"DATA\MISSIONS\OL_REF\ol_ref.ini", """
            [Mission]

            [Trigger]
            nickname = ol_lock
            InitState = ACTIVE
            Cnd_True = no_params
            Act_LockDock = Player, Li01_01, lock
            """);
        var session = ws.Session("act");
        var host = new TestAgentHost(session);

        var preview = Ok(host, "rename_item", """{ "ref": "obj:Li01_01", "new_name": "Li01_station", "preview": true }""");
        var asks = Error(host, "rename_item", """{ "ref": "obj:Li01_01", "new_name": "Li01_station" }""");

        Assert.Contains(@"It also changes 1 section of a mission script that names the item, in DATA\MISSIONS\OL_REF\ol_ref.ini.",
            asks.Message);
        Assert.Contains(Texts(preview["changes"]), c => c.Contains("ol_lock", StringComparison.Ordinal));
        Assert.Equal(1, (long?)preview["versions"]![@"DATA\MISSIONS\OL_REF\ol_ref.ini"]);
        Assert.False(session.CanUndo);

        // The result gives the new version of each script that the rename changed (step 1 of MCP1-3).
        var renamed = Ok(host, "rename_item", """{ "ref": "obj:Li01_01", "new_name": "Li01_station", "confirm": true }""");
        Assert.Equal(2, (long?)renamed["versions"]![@"DATA\MISSIONS\OL_REF\ol_ref.ini"]);
        Assert.Single(renamed["versions"]!.AsObject());
    }

    /// <summary>The scene workspace with a mission script whose trigger ol_lock names the station Li01_01, and the
    /// trigger ol_spare.</summary>
    private static (TestWorkspace Ws, EditSession Session, TestAgentHost Host) SceneWithMission()
    {
        var ws = SceneWorkspace.Create();
        ws.WriteBase(MissionScript, """
            [Mission]

            [Trigger]
            nickname = ol_lock
            InitState = ACTIVE
            Cnd_True = no_params
            Act_LockDock = Player, Li01_01, lock

            [Trigger]
            nickname = ol_spare
            Cnd_True = no_params
            """);
        var session = ws.Session("act");
        return (ws, session, new TestAgentHost(session));
    }

    private const string MissionScript = @"DATA\MISSIONS\OL_REF\ol_ref.ini";

    /// <summary>True when the mission script has the trigger.</summary>
    private static bool HasTrigger(EditSession session, string name) =>
        session.OpenDocument(MissionScript)!.IndexOf(new SectionIdentity("Trigger", name)) >= 0;

    /// <summary>One delete_items call with an item of a system and a mission item runs all commands in one batch (section
    /// 7.2 of the MCP1 design). So it is one entry with the label "Delete 2 items", and the result gives the version of
    /// the script. One undo puts back both items.</summary>
    [Fact]
    public void ADeleteOfAnItemOfASystemAndOfAMissionItemIsOneEntry()
    {
        var (ws, session, host) = SceneWithMission();
        using var _ = ws;
        var script = MissionScript.Replace(@"\", @"\\");

        var result = Ok(host, "delete_items", $$"""{ "refs": [ "obj:Li01_dock", "trg:{{script}}#ol_spare" ], "confirm": true }""");

        Assert.Equal((EditOrigin.Agent, "Agent: Delete 2 items"), (session.UndoOrigin, session.UndoLabel));
        Assert.Equal(["obj:Li01_dock", $"trg:{MissionScript}#ol_spare"], result["deletes"]!.AsArray().Select(d => (string?)d!["ref"]));
        Assert.Equal(2, (long?)result["versions"]![MissionScript]);
        Assert.NotNull(result["inverse"]);
        Assert.Null(session.Get(SceneWorkspace.Object("Li01_dock")));
        Assert.False(HasTrigger(session, "ol_spare"));
        Assert.Equal(1, session.Revision);

        session.Undo();
        Assert.NotNull(session.Get(SceneWorkspace.Object("Li01_dock")));
        Assert.True(HasTrigger(session, "ol_spare"));
        Assert.False(session.CanUndo);
    }

    /// <summary>One duplicate_items call with an item of a system and a mission item is one entry. The offset moves no
    /// copy here, and the result warns about the copy of the station without a position and about the copy of the
    /// trigger.</summary>
    [Fact]
    public void ADuplicateOfAnItemOfASystemAndOfAMissionItemIsOneEntry()
    {
        var (ws, session, host) = SceneWithMission();
        using var _ = ws;
        var script = MissionScript.Replace(@"\", @"\\");

        var result = Ok(host, "duplicate_items", $$"""{ "refs": [ "obj:Li01_01", "trg:{{script}}#ol_spare" ], "offset": [100, 0, 0] }""");

        var adds = Texts(result["adds"]);
        Assert.Equal("Agent: Duplicate 2 items", session.UndoLabel);
        Assert.Equal($"trg:{MissionScript}#ol_spare_2", adds[^1]);
        var warning = Assert.Single(result["warnings"]!.AsArray(), w => (string?)w!["ref"] == adds[^1])!;
        Assert.Equal($"The copy {adds[^1]} has no position, so the offset did not move it.", (string?)warning["message"]);
        Assert.Contains(result["warnings"]!.AsArray(), w => (string?)w!["ref"] == adds[0] &&
                                                            ((string?)w["message"])!.Contains("has no position", StringComparison.Ordinal));
        Assert.True(HasTrigger(session, "ol_spare_2"));
        Assert.Equal(1, session.Revision);

        session.Undo();
        Assert.False(HasTrigger(session, "ol_spare_2"));
        Assert.All(adds.SkipLast(1), a => Assert.Throws<EditException>(() => ItemRefs.ResolveSection(session, ItemRefs.Parse(a))));
    }

    /// <summary>
    /// The preview and the result of delete_items give the fixes and the "Missing" lines of the plan of the Scene
    /// delete (issue #21). The delete of the ring zone removes its exclusion in the cloud file. Two planets with one
    /// nickname name the ring. The editor cannot change their sections, so their ring lines show "Missing". The question
    /// names both kinds.
    /// </summary>
    [Fact]
    public void ADeleteGivesTheFixesAndTheMissingLinesOfThePlan()
    {
        var (ws, session, host) = Scene(SceneWorkspace.Li01Text +
                                        "\n[Object]\nnickname = Li01_planet\narchetype = planet1\nring = Zone_ring\n");
        using var _ = ws;
        var report = ScenePlans.Delete(session, [SceneWorkspace.Zone("Zone_ring")]).Report(session);
        static (string?, string?)[] Fixes(JsonObject result) =>
            result["fixes"]!.AsArray().Select(f => ((string?)f!["ref"], (string?)f["key"])).ToArray();
        static (string?, string?)[] Missing(JsonObject result) =>
            result["missing"]!.AsArray().Select(m => ((string?)m!["ref"], (string?)m["key"])).ToArray();

        var preview = Ok(host, "delete_items", """{ "refs": ["zone:Zone_ring"], "preview": true }""");
        var asks = Error(host, "delete_items", """{ "refs": ["zone:Zone_ring"] }""");
        var done = Ok(host, "delete_items", """{ "refs": ["zone:Zone_ring"], "confirm": true }""");

        var fixes = report.Fixes.Select(f => ((string?)f.Ref, (string?)f.Key)).ToArray();
        var missing = report.Missing.Select(m => ((string?)m.Ref, (string?)m.Key)).ToArray();
        Assert.Contains(fixes, f => f.Item1!.Contains("cloud.ini", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, missing.Length);
        Assert.All(missing, m => Assert.Equal("ring", m.Item2));
        foreach (var result in new[] { preview, done })
        {
            Assert.Equal(fixes, Fixes(result));
            Assert.Equal(missing, Missing(result));
        }
        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.Contains("It also changes", asks.Message);
        Assert.Contains("show 'Missing'", asks.Message);
        Assert.Null(session.Get(SceneWorkspace.Zone("Zone_ring")));
    }

    /// <summary>For an agent, a plan that leaves "Missing" lines needs confirm: true, also when the editor does not ask
    /// (section 4.0.5 of the M6b design, item 6).</summary>
    [Fact]
    public void APlanThatLeavesMissingLinesNeedsAConfirmationOfTheAgent()
    {
        var (ws, session, _) = Scene();
        using var __ = ws;
        var plan = new CommandPlan(EditCommand.Group("Delete x", []))
        {
            MissionMissing = [new ResultMissing(@"trg:DATA\MISSIONS\M01A\m01a.ini#t1", "Act_Spawn", "The game ignores the line.", false)],
        };

        Assert.False(plan.NeedsConfirmation);
        Assert.Equal("The edit 'Delete x' changes more than its targets. After the edit, lines of " +
                     @"trg:DATA\MISSIONS\M01A\m01a.ini#t1 show 'Missing'.", EditTools.ConfirmationOf(session, plan));
        Assert.Null(EditTools.ConfirmationOf(session, new CommandPlan(EditCommand.Group("Set x", []))));
    }

    [Fact]
    public void ADeleteAboveTheItemLimitOrOfADataItemRefuses()
    {
        var (ws, session, host) = Scene();
        using var _ = ws;
        var many = string.Join(", ", Enumerable.Repeat(Json("obj:Li01_dock"), 201));

        var limit = Error(host, "delete_items", $$"""{ "refs": [{{many}}] }""");
        host.TestLimits = new AgentLimits { EditItems = 1 };
        var small = Error(host, "delete_items", """{ "refs": ["obj:Li01_dock", "obj:Li01_child"] }""");
        var archetype = ItemRefs.Canonical(session,
            new SectionRef(ListWorkspace.SolarPath, new SectionIdentity("Solar", "station1")));
        var data = Error(host, "delete_items", $$"""{ "refs": [{{Json(archetype)}}] }""");
        // A base of the game refuses with the reason of the delete of a base.
        var gameBase = Error(host, "delete_items", """{ "refs": ["base:Li01_01_Base"] }""");
        var missing = Call(host, "delete_items", """{ "refs": ["obj:none"] }""");

        Assert.Equal(("limit", "EditItems", "One call can name at most 200 items in refs. Split the call."), limit);
        Assert.Equal(("limit", "EditItems"), (small.Code, small.Detail));
        Assert.Equal("refused", data.Code);
        Assert.Contains("the Scene can delete only an object", data.Message);
        Assert.Equal(("refused", OpenLancer.Data.Editing.Bases.BasePlans.LowerBase), (gameBase.Code, gameBase.Detail));
        Assert.Equal(("not_found", "refs[0]"), ((string?)missing.Content["code"], (string?)missing.Content["field"]));
        Assert.False(session.CanUndo);
    }

    /// <summary>duplicate_items with an offset moves the copy of a station and the copy of its child by the offset. The
    /// move is in the same entry (review finding R6 of MCP1-2).</summary>
    [Fact]
    public void ADuplicateWithAnOffsetMovesEachCopyAndItsChildren()
    {
        var (ws, session, host) = Scene(SceneWorkspace.Li01Text + "\n" + Outpost);
        using var _ = ws;

        var preview = Ok(host, "duplicate_items",
            """{ "refs": ["obj:Li01_outpost", "light:Li01/Li01_lamp"], "offset": [1000, 0, -5], "preview": true }""");
        var result = Ok(host, "duplicate_items", """{ "refs": ["obj:Li01_outpost", "light:Li01/Li01_lamp"], "offset": [1000, 0, -5] }""");

        var adds = Texts(result["adds"]);
        Assert.Equal(3, adds.Length);
        Assert.Equal(adds, Texts(preview["adds"]));
        Assert.Empty(result["changes"]!.AsArray());
        Assert.Equal("Agent: Duplicate Li01_outpost and 2 more", (string?)result["undo_label"]);
        var copies = adds.Select(a => ItemRefs.ResolveSection(session, ItemRefs.Parse(a))).ToList();
        Assert.Equal(["1100, 0, -5", "1150, 10, -5", "1000, 0, -5"], copies.Select(c => Line(session, c, "pos")));
        Assert.Equal("100, 0, 0", Line(session, SceneWorkspace.Object("Li01_outpost"), "pos"));
        Assert.Equal(1, session.Revision);

        session.Undo();
        Assert.All(copies, c => Assert.Null(session.Get(c)));
    }

    /// <summary>A copy without a position does not move by the offset. The result warns about it, so the agent knows
    /// that the copy is not at the offset (review finding of MCP1-2, step 3).</summary>
    [Fact]
    public void ADuplicateWithAnOffsetWarnsAboutACopyWithoutAPosition()
    {
        var (ws, session, host) = Scene(SceneWorkspace.Li01Text + "\n" + Outpost);
        using var _ = ws;

        var result = Ok(host, "duplicate_items", """{ "refs": ["obj:Li01_dock", "light:Li01/Li01_lamp"], "offset": [100, 0, 0] }""");

        var adds = Texts(result["adds"]);
        var copies = adds.Select(a => ItemRefs.ResolveSection(session, ItemRefs.Parse(a))).ToList();
        Assert.Equal([null, "100, 0, 0"], copies.Select(c => Line(session, c, "pos")));
        var warning = Assert.Single(result["warnings"]!.AsArray())!;
        Assert.Equal(adds[0], (string?)warning["ref"]);
        Assert.Equal($"The copy {adds[0]} has no position, so the offset did not move it. To move it, give it a pos " +
                     "with set_fields.", (string?)warning["message"]);
        Assert.Equal(1, session.Revision);
    }

    [Fact]
    public void ADuplicateWithoutAnOffsetKeepsThePlaceAndAGateRefuses()
    {
        var (ws, session, host) = Scene(SceneWorkspace.Li01Text + "\n" + Outpost);
        using var _ = ws;

        var copy = Ok(host, "duplicate_items", """{ "refs": ["obj:Li01_outpost"] }""");
        var gate = Error(host, "duplicate_items", """{ "refs": ["obj:Li01_to_Li02"] }""");

        var first = ItemRefs.ResolveSection(session, ItemRefs.Parse(Texts(copy["adds"])[0]));
        Assert.Equal("100, 0, 0", Line(session, first, "pos"));
        Assert.Equal("refused", gate.Code);
        Assert.Equal("Li01_to_Li02 is a jump gate. This version cannot copy jump gates or jump holes, because a copy has no " +
                     "partner. To make a pair, use the jump connection tool connection_create of the agent server.", gate.Message);
        Assert.Equal(1, session.Revision);
    }

    /// <summary>A new object of a jump archetype refuses in scene_create_object and scene_spawn_asset, because it would
    /// have no partner, and the text names connection_create. set_fields refuses the goto line of a gate, because it
    /// links the pair.</summary>
    [Fact]
    public void TheSceneToolsRefuseAGateAloneAndSetFieldsRefusesItsGotoLine()
    {
        var (ws, session, host) = Scene();
        using var _ = ws;

        var create = Error(host, "scene_create_object",
            """{ "system": "Li01", "template": "solar", "archetype": "jumpgate", "position": [0, 0, 0] }""");
        var spawn = Error(host, "scene_spawn_asset",
            """{ "system": "Li01", "asset": "asset:solar_archetype/jumpgate", "position": [0, 0, 0] }""");
        var jump = Error(host, "set_fields", """{ "ref": "obj:Li01_to_Li02", "fields": { "goto": "Li02, Li02_01, x" } }""");

        Assert.Equal(("invalid_value", SceneEditTools.ArchetypeTemplate), (create.Code, create.Detail));
        Assert.Equal("refused", spawn.Code);
        foreach (var message in new[] { create.Message, spawn.Message })
        {
            Assert.StartsWith("The archetype jumpgate is a jump gate.", message);
            Assert.Contains("use the jump connection tool connection_create of the agent server", message);
        }
        Assert.Equal(("refused", MissionErrors.FieldNotWritable), (jump.Code, jump.Detail));
        Assert.Contains("connection_create", jump.Message);
        Assert.Equal(0, session.Revision);
    }

    /// <summary>
    /// delete_items takes a system that the active mod adds. The delete always asks, and it takes the system file and
    /// the gate of Li02 that goes to the system. A call can also name an item of the system, which goes with its
    /// system. Undo puts back all of it. A system of the game refuses with the reason.
    /// </summary>
    [Fact]
    public void DeleteItemsDeletesASystemOfTheActiveModWithItsPartners()
    {
        using var ws = ConnectionWorkspace.Create();
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        var av01 = NewSystemWorkspace.System("Av01");
        var partner = new SectionRef(ListWorkspace.Li02Path, new SectionIdentity("Object", "Li02_to_Av01"));
        Ok(host, "system_create", """{ "nickname": "Av01", "name": "Avalon", "like": "Li02", "map_pos": [4, 5] }""");
        Ok(host, "connection_create", """{ "kind": "jump_gate", "from": { "system": "Av01" }, "to": { "system": "Li02" } }""");

        var asks = Error(host, "delete_items", """{ "refs": ["system:Av01"] }""");
        var game = Error(host, "delete_items", """{ "refs": ["system:Li01"], "confirm": true }""");
        var done = Ok(host, "delete_items", """{ "refs": ["system:Av01", "obj:Av01_sun"], "confirm": true }""");

        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.Contains("obj:Li02_to_Av01", asks.Message);
        Assert.Equal(("refused", SystemPlans.GameSystem), (game.Code, game.Detail));
        Assert.Equal("Li01 is a system of the game or of a lower mod. This version deletes only systems that the active mod " +
                     "adds.", game.Message);
        var deletes = done["deletes"]!.AsArray().Select(d => (string)d!["ref"]!).ToList();
        Assert.Contains("system:Av01", deletes);
        Assert.Contains("obj:Li02_to_Av01", deletes);
        Assert.Equal("Agent: Delete 2 items", (string?)done["undo_label"]);
        Assert.Null(session.Get(av01));
        Assert.Null(session.Get(partner));
        Assert.False(session.OpenDocument(NewSystemWorkspace.NewPath)!.State.Exists);

        Ok(host, "undo");
        Assert.NotNull(session.Get(av01));
        Assert.NotNull(session.Get(partner));
        Assert.True(session.OpenDocument(NewSystemWorkspace.NewPath)!.State.Exists);
    }

    /// <summary>rename_item takes a system that the active mod adds. A mission script names the system, so the rename
    /// asks first, and then it changes the mission line too. The result gives the old and the new system: reference.
    /// A system of the game refuses with the reason.</summary>
    [Fact]
    public void RenameItemRenamesASystemOfTheActiveMod()
    {
        using var ws = ConnectionWorkspace.Create();
        var session = ws.Session("act");
        var host = new TestAgentHost(session);
        Ok(host, "system_create", """{ "nickname": "Av01", "name": "Avalon", "like": "Li02", "map_pos": [4, 5] }""");

        var asks = Error(host, "rename_item", """{ "ref": "system:Av01", "new_name": "Av02" }""");
        var game = Error(host, "rename_item", """{ "ref": "system:Li01", "new_name": "Li09", "confirm": true }""");
        var done = Ok(host, "rename_item", """{ "ref": "system:Av01", "new_name": "Av02", "confirm": true }""");

        Assert.Equal(("needs_confirmation", EditTools.ConfirmChanges), (asks.Code, asks.Detail));
        Assert.Equal(("refused", SystemPlans.GameSystem), (game.Code, game.Detail));
        Assert.Equal("Li01 is a system of the game or of a lower mod. This version renames only systems that the active mod " +
                     "adds.", game.Message);
        var rename = Assert.Single(done["renames"]!.AsArray())!;
        Assert.Equal(("system:Av01", "system:Av02"), ((string?)rename["from"], (string?)rename["to"]));
        Assert.Equal(("Agent: Rename Av01 to Av02", "system:Av02"), ((string?)done["undo_label"], (string?)done["select"]));
        Assert.Contains(done["warnings"]!.AsArray(), w => ((string)w!["message"]!).StartsWith(
            "A save game in Av01 does not find the system after the rename.", StringComparison.Ordinal));
        Assert.NotNull(session.Get(NewSystemWorkspace.System("Av02")));
        var trigger = new SectionRef(NewSystemWorkspace.MissionPath, new SectionIdentity("Trigger", "ol_enter"));
        Assert.Equal("Av02", Line(session, trigger, "Cnd_SystemEnter"));
    }

    /// <summary>The command through the command runner of the editor and the tool give the same W (section 13.1, item
    /// 7 of the MCP1 design). The runner gives the edit origin User and the tool gives Agent, with the same
    /// label.</summary>
    [Theory]
    [InlineData("rename_item", """{ "ref": "obj:Li01_01", "new_name": "Li01_01b", "confirm": true }""")]
    [InlineData("delete_items", """{ "refs": ["obj:Li01_01"], "confirm": true }""")]
    [InlineData("duplicate_items", """{ "refs": ["obj:Li01_01"] }""")]
    [InlineData("set_fields", """{ "ref": "obj:Li01_01", "fields": { "pos": [1, 2, 3], "loadout": null } }""")]
    public void TheRunnerAndTheToolGiveTheSameWOfTheScene(string tool, string arguments)
    {
        Func<EditSession, EditPlan> command = tool switch
        {
            "rename_item" => s => SceneCommands.Rename(s, Station, "Li01_01b"),
            "delete_items" => s => SceneCommands.Delete(s, [Station]),
            "duplicate_items" => s => SceneCommands.Duplicate(s, [Station]),
            _ => s => FieldCommands.SetFields(s, Station,
            [
                KeyValuePair.Create("pos", JsonNode.Parse("[1, 2, 3]")),
                KeyValuePair.Create("loadout", (JsonNode?)null),
            ]),
        };
        using var a = SceneWorkspace.Create();
        var expected = a.Session("act");
        var runner = FakeCommandHost.Runner(expected).Run(command);
        using var b = SceneWorkspace.Create();
        var session = b.Session("act");

        Ok(new TestAgentHost(session), tool, arguments);

        Assert.Equal(EditStatus.Applied, runner.Status);
        foreach (var path in new[] { SceneWorkspace.Li01Path, SceneWorkspace.MissionPath, SceneWorkspace.KnowledgeMapPath })
            Assert.Equal(W(expected, path), W(session, path));
        Assert.Equal((EditOrigin.User, EditOrigin.Agent), (expected.UndoOrigin, session.UndoOrigin));
        Assert.Equal(EditBatch.AgentPrefix + expected.UndoLabel, session.UndoLabel);
    }

    [Fact]
    public void TheRunnerAndTheToolGiveTheSameWAndTextOfASetText()
    {
        var gun = ItemWorkspace.Gun("gun1");
        using var a = ItemWorkspace.Create();
        var expected = a.Session("act");
        FakeCommandHost.Runner(expected).Run(s => FieldCommands.SetText(s, gun, "ids_name", "My Gun"));
        using var b = ItemWorkspace.Create();
        var session = b.Session("act");

        Ok(new TestAgentHost(session), "set_text", $$"""{ "ref": {{Json(ItemRefs.Of(gun))}}, "field": "name", "text": "My Gun" }""");

        Assert.Equal(W(expected, ItemWorkspace.WeaponsPath), W(session, ItemWorkspace.WeaponsPath));
        Assert.Equal(new ItemTexts(expected, _ => "", _ => "").TextOf(gun, "ids_name"),
            new ItemTexts(session, _ => "", _ => "").TextOf(gun, "ids_name"));
        Assert.Equal(EditBatch.AgentPrefix + expected.UndoLabel, session.UndoLabel);
    }

    /// <summary>
    /// rename_item on the thn: reference of a new cutscene moves its file in one Undo step. The lines of the active mod
    /// that name it change too. A line of the lower layer keeps the old path, so the call asks first. The result gives
    /// the line as "Missing". Then delete_items asks again, because lines name the script. The result gives the
    /// deleted script and the lines that show "Missing".
    /// </summary>
    [Fact]
    public void ARenameAndADeleteOfANewCutsceneAskWhenLinesKeepThePath()
    {
        using var ws = CutsceneFilesTests.Install(CutsceneFilesTests.Trigger,
            deck: $"set_script = {CutsceneFilesTests.FlybyValue}\n");
        var session = ws.Session("act");
        CutsceneFilesTests.NewFlyby(session);
        CutsceneFilesTests.AddLines(session);
        var host = new TestAgentHost(session);
        var from = "thn:" + CutsceneFilesTests.Flyby;
        var to = "thn:" + CutsceneFilesTests.Renamed;
        var arguments = $$"""{ "ref": {{Json(from)}}, "new_name": "flyby_2" }""";

        var ask = Error(host, "rename_item", arguments);
        var rename = Ok(host, "rename_item", """{ "confirm": true, """ + arguments[2..]);

        Assert.Equal(("needs_confirmation", "ConfirmChanges"), (ask.Code, ask.Detail));
        Assert.Contains("show 'Missing'", ask.Message);
        Assert.Equal($$"""[{"from":{{Json(from)}},"to":{{Json(to)}}}]""", rename["renames"]!.ToJsonString());
        Assert.Equal(2, rename["changes"]!.AsArray().Count);
        Assert.Equal("set_script", (string?)rename["missing"]!.AsArray().Single()!["key"]);
        Assert.Equal("Agent: Rename cutscene flyby to flyby_2", session.UndoLabel);
        Assert.Null(session.Cutscene(CutsceneFilesTests.Flyby));

        var deleteArguments = $$"""{ "refs": [{{Json(to)}}] }""";
        var askDelete = Error(host, "delete_items", deleteArguments);
        var delete = Ok(host, "delete_items", """{ "confirm": true, """ + deleteArguments[2..]);

        Assert.Equal("needs_confirmation", askDelete.Code);
        Assert.Equal([to], delete["deletes"]!.AsArray().Select(d => (string?)d!["ref"]));
        Assert.Equal(["Act_CallThorn", "set_script"],
            delete["missing"]!.AsArray().Select(m => (string?)m!["key"]).Order());
        Assert.Null(session.Cutscene(CutsceneFilesTests.Renamed));
        session.Undo();
        Assert.NotNull(session.Cutscene(CutsceneFilesTests.Renamed));
    }

    /// <summary>
    /// A new cutscene without lines takes a rename and a delete with no question. A retail script refuses both with
    /// NotNewCutscene. A name that is not valid, a path in use and an unknown script refuse with their codes and the
    /// argument. A refusal changes nothing.
    /// </summary>
    [Fact]
    public void TheRefusalsOfARenameAndADeleteOfACutsceneNameTheirArgument()
    {
        using var ws = CutsceneFilesTests.Install();
        var session = ws.Session("act");
        CutsceneFilesTests.NewFlyby(session);
        session.Execute(ThnEdits.NewCutscene(CutsceneFilesTests.Renamed, ThnTemplates.NewScript()));
        var host = new TestAgentHost(session);
        var flyby = Json("thn:" + CutsceneFilesTests.Flyby);
        var retail = Json(@"thn:DATA\SCRIPTS\x.thn");
        var revision = session.Revision;

        (string?, string?, string?) Refusal(string tool, string arguments)
        {
            var result = Call(host, tool, arguments);
            Assert.True(result.IsError, result.Text);
            return ((string?)result.Content["code"], (string?)result.Content["detail"], (string?)result.Content["field"]);
        }

        Assert.Equal(("refused", CutsceneFiles.NotNewCutscene, "ref"),
            Refusal("rename_item", $$"""{ "ref": {{retail}}, "new_name": "y" }"""));
        Assert.Equal(("refused", CutsceneFiles.NotNewCutscene, "refs[1]"),
            Refusal("delete_items", $$"""{ "refs": [{{flyby}}, {{retail}}] }"""));
        Assert.Equal(("invalid_value", MissionErrors.NameInvalid, "new_name"),
            Refusal("rename_item", $$"""{ "ref": {{flyby}}, "new_name": "fly by" }"""));
        Assert.Equal(("name_taken", MissionErrors.PathInUse, "new_name"),
            Refusal("rename_item", $$"""{ "ref": {{flyby}}, "new_name": "flyby_2" }"""));
        Assert.Equal(("not_found", ItemRefs.NotFound, "ref"),
            Refusal("rename_item", $$"""{ "ref": {{Json(@"thn:DATA\MODS\act\CUTSCENES\nobody.thn")}}, "new_name": "y" }"""));
        Assert.Equal(revision, session.Revision);

        var rename = Ok(host, "rename_item", $$"""{ "ref": {{flyby}}, "new_name": "flyby_3" }""");
        var delete = Ok(host, "delete_items", $$"""{ "refs": [{{Json("thn:" + CutsceneFilesTests.Renamed)}}] }""");

        Assert.Empty(rename["changes"]!.AsArray());
        Assert.Empty(delete["missing"]!.AsArray());
        Assert.NotNull(session.Cutscene(@"DATA\MODS\act\CUTSCENES\flyby_3.thn"));
    }

    /// <summary>
    /// list_cutscenes leaves out a saved new cutscene after delete_items, also when the edit view still has its file
    /// until the save. An undo gives the row back.
    /// </summary>
    [Fact]
    public void ListCutscenesLeavesOutADeletedSavedCutscene()
    {
        using var ws = CutsceneFilesTests.Install();
        var session = ws.Session("act");
        CutsceneFilesTests.NewFlyby(session);
        Assert.True(session.Save().Saved);
        var host = new TestAgentHost(session);
        var flyby = "thn:" + CutsceneFilesTests.Flyby;

        List<string?> Rows() =>
            [.. Ok(host, "list_cutscenes", """{ "text": "flyby" }""")["rows"]!.AsArray().Select(r => (string?)r!["ref"])];

        Assert.Equal([flyby], Rows());
        Ok(host, "delete_items", $$"""{ "refs": [{{Json(flyby)}}] }""");
        Assert.Empty(Rows());
        session.Undo();
        Assert.Equal([flyby], Rows());
    }

    /// <summary>Each section of a file of W with its lines, in file order.</summary>
    private static string[] W(EditSession session, string path) =>
        session.Sections(path).SelectMany(s => session.Get(s)!.Entries
            .Select(e => $"{e.Name} = {FieldEdit.FormatLine(e.Values)}").Prepend($"[{s.Id}]")).ToArray();
}
