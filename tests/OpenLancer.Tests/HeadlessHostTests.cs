using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Games;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Studio.Agent;
using Xunit;
using static OpenLancer.Tests.AgentCalls;

namespace OpenLancer.Tests;

/// <summary>
/// The host without a window with edits (section 6.2 and section 13.2, items 6 and 7 of the MCP1 design). The tests
/// cover the lock of the mod and the recovery file 2 seconds after the last edit and at the close. They also cover a
/// waiting recovery file, a mod in the OpenLancer repo, a profile in a game folder, <c>--no-save</c> and the replay
/// with <c>--preview</c>.
/// </summary>
public sealed class HeadlessHostTests
{
    private const string Move = """{ "ref": "obj:Li01_01", "fields": { "pos": [10, 20, 30] } }""";
    private const string MoveAgain = """{ "ref": "obj:Li01_01", "fields": { "pos": [40, 50, 60] } }""";

    private static string Recovery(TestWorkspace ws) => RecoveryFile.PathOf(ws.ModFolder("act"));

    private static string? Line(EditSession session, string key) =>
        AgentEditToolTests.Line(session, SceneWorkspace.Object("Li01_01"), key);

    /// <summary>The host takes the lock of the mod and edits. It writes the recovery file 2 seconds after the last edit,
    /// and again when it closes. A new session then finds the edits.</summary>
    [Fact]
    public void AnEditGoesIntoTheRecoveryFileTwoSecondsLaterAndAtTheClose()
    {
        using var ws = SceneWorkspace.Create();
        var clock = new FakeClock();
        var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { Clock = clock });

        var before = host.Idle();
        Ok(host, "set_fields", Move);
        var wait = host.Idle();
        clock.Advance(TimeSpan.FromSeconds(1.5));
        var shorter = host.Idle();
        var early = File.Exists(Recovery(ws));
        clock.Advance(TimeSpan.FromSeconds(0.5));
        var written = host.Idle();
        var first = File.Exists(Recovery(ws));
        Ok(host, "set_fields", MoveAgain);
        var holds = host.Session.HoldsLock;
        host.Dispose();
        var session = ws.Session("act");
        var restored = session.RestoreRecovery();

        Assert.True(holds);
        Assert.Null(before);
        Assert.Equal(TimeSpan.FromSeconds(2), wait);
        Assert.Equal(TimeSpan.FromSeconds(0.5), shorter);
        Assert.False(early);
        Assert.Null(written);
        Assert.True(first);
        Assert.Empty(restored);
        Assert.Equal("40, 50, 60", Line(session, "pos"));
    }

    /// <summary>The 2 seconds start again at each edit, as in the editor (section 6.2 of the MCP1 design). So the host
    /// writes the recovery file 2 seconds after the last edit of a series, not 2 seconds after its first edit.</summary>
    [Fact]
    public void EachEditStartsTheTwoSecondsAgain()
    {
        using var ws = SceneWorkspace.Create();
        var clock = new FakeClock();
        using var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { Clock = clock });

        Ok(host, "set_fields", Move);
        clock.Advance(TimeSpan.FromSeconds(1.5));
        Ok(host, "set_fields", MoveAgain);
        clock.Advance(TimeSpan.FromSeconds(1));
        var wait = host.Idle();
        var early = File.Exists(Recovery(ws));
        clock.Advance(TimeSpan.FromSeconds(1));
        var written = host.Idle();

        Assert.Equal(TimeSpan.FromSeconds(1), wait);
        Assert.False(early);
        Assert.Null(written);
        Assert.True(File.Exists(Recovery(ws)));
    }

    /// <summary>The recovery file of the host also keeps the unsaved [Data] lines and binary files of the mod, 2 seconds
    /// after the last edit and at the close. A new session restores them.</summary>
    [Fact]
    public void TheRecoveryFileKeepsTheDataLinesAndTheBinaryFilesOfTheMod()
    {
        using var ws = FreelancerIniDataTests.Workspace();
        var clock = new FakeClock();
        var copy = RecoveryFile.AssetPathOf(ws.ModFolder("act"), ContentHash.Of(ModAssetDocumentTests.BankBytes));
        JsonNode json;

        using (var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { Clock = clock }))
        {
            host.Session.Execute(FreelancerIniDataTests.NewVoices());
            host.Session.Execute(EditCommand.NewAsset(ModAssetDocumentTests.Bank, ModAssetDocumentTests.BankBytes));
            clock.Advance(HeadlessHost.RecoveryDelay);
            Assert.Null(host.Idle());
            json = JsonNode.Parse(File.ReadAllText(Recovery(ws)))!;
            Assert.True(File.Exists(copy));
            host.Session.Execute(EditCommand.SetAsset(ModAssetDocumentTests.Bank, ModAssetDocumentTests.OtherBankBytes));
        }
        var session = ws.Session("act");
        var restored = session.RestoreRecovery();

        Assert.Equal(4, (int)json["formatVersion"]!);
        Assert.Contains(json["files"]!.AsArray(), f => (string)f!["path"]! == @"EXE\freelancer.ini");
        Assert.False(File.Exists(copy));
        Assert.Empty(restored);
        Assert.Equal(new[] { new DataLine("voices", FreelancerIniDataTests.VoicesValue) }, session.DataLines!.Lines);
        Assert.Equal(ModAssetDocumentTests.OtherBankBytes, session.AssetBytes(ModAssetDocumentTests.Bank));
    }

    /// <summary>A replay keeps no unsaved edits, so its host writes no recovery file.</summary>
    [Fact]
    public void AHostWithoutTheRecoveryWritesNoRecoveryFile()
    {
        using var ws = SceneWorkspace.Create();
        var clock = new FakeClock();

        using (var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { Clock = clock, WritesRecovery = false }))
        {
            Ok(host, "set_fields", Move);
            clock.Advance(TimeSpan.FromSeconds(5));
            Assert.Null(host.Idle());
        }

        Assert.False(File.Exists(Recovery(ws)));
    }

    /// <summary>A recovery file of an earlier session stops the edits until the user decides (section 6.2 of the MCP1
    /// design). <c>--discard-recovery</c> deletes it, and <c>--restore-recovery</c> restores its edits as one Undo
    /// step.</summary>
    [Fact]
    public void AWaitingRecoveryFileStopsTheEditsUntilTheUserDecides()
    {
        using var ws = SceneWorkspace.Create();
        void Earlier()
        {
            using var earlier = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions());
            Ok(earlier, "set_fields", Move);
        }

        Earlier();
        var messages = new StringWriter();
        string? kept;
        (string? Code, string? Detail, string? Message) refused;
        using (var keep = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { Messages = messages }))
        {
            kept = keep.NoEditReason;
            refused = Error(keep, "set_fields", MoveAgain);
        }
        using (var discard = HeadlessHost.Open(ws.ProfilePath, "act",
                   new HeadlessOptions { Recovery = RecoveryChoice.Discard, Messages = messages }))
        {
            Assert.Null(discard.NoEditReason);
            Assert.False(File.Exists(Recovery(ws)));
            Assert.Null(Line(discard.Session, "pos"));
        }
        Earlier();
        using (var restore = HeadlessHost.Open(ws.ProfilePath, "act",
                   new HeadlessOptions { Recovery = RecoveryChoice.Restore, Messages = messages }))
        {
            Assert.Null(restore.NoEditReason);
            Assert.Equal("10, 20, 30", Line(restore.Session, "pos"));
            Assert.Equal("Restore unsaved edits", restore.Session.UndoLabel);
            // The restored edits are unsaved edits of this session, so the host keeps them in a new recovery file.
            Assert.InRange(restore.Idle()!.Value, TimeSpan.FromTicks(1), HeadlessHost.RecoveryDelay);
        }

        Assert.Equal("The mod act has unsaved edits of an earlier session in its recovery file. Restore them in the " +
                     "editor, or start the server with --restore-recovery or --discard-recovery.", kept);
        Assert.Equal(("read_only", "NotEditable", kept), refused);
        Assert.Contains("The server deleted the unsaved edits of the earlier session.", messages.ToString());
        Assert.Contains("The server restored the unsaved edits of the earlier session. Save them to keep them.",
            messages.ToString());
    }

    /// <summary>A mod in the OpenLancer repo opens read-only and without the lock (section 13.2, item 7 and decision
    /// D738 of the MCP1 design). The editor can still edit it.</summary>
    [Fact]
    public void ARepoModOpensWithoutTheLockAndGivesReadOnly()
    {
        using var ws = SceneWorkspace.Create();
        File.WriteAllText(Path.Combine(ws.Root, RepoCheck.MarkerFile), "");

        using var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions());
        var editor = ws.Session("act");

        const string Text = "The mod 'act' is part of the OpenLancer repo, so its files are tracked files. The server " +
                            "without a window never changes this mod. Use the agent server of the editor.";
        Assert.Equal(("read_only", "NotEditable", Text), Error(host, "set_fields", Move));
        Assert.False(host.Session.HoldsLock);
        Assert.True(editor.HoldsLock);
        Assert.Equal(AgentTools.All, host.Tools);
    }

    /// <summary>The host with edits and the host that only reads start the build of the index of the cutscene uses when
    /// they open the profile (#87). So the first check after a change that breaks an item of a cutscene does not wait
    /// for the build.</summary>
    [Fact]
    public void TheHostStartsTheIndexOfTheCutsceneUsesWhenItOpens()
    {
        using var ws = SceneWorkspace.Create();

        using (var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions()))
        {
            Assert.True(host.Session.Uses.IsStarted);
            _ = host.Session.Uses.LastBuild;
        }

        using var reader = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");
        Assert.True(reader.Session.Uses.IsStarted);
        _ = reader.Session.Uses.LastBuild;
    }

    /// <summary>A profile in a game folder opens read-only, as the session does in the editor (section 8.2, item 7 of
    /// the MCP1 design). The host writes nothing into the game folder.</summary>
    [Fact]
    public void AProfileInAGameFolderGivesReadOnly()
    {
        using var ws = SceneWorkspace.Create();
        var inside = Path.Combine(ws.Base, "inside.json");
        File.WriteAllText(inside, """{ "base": ".", "mods": [ "../mods/act" ] }""");

        using var host = HeadlessHost.Open(inside, "act", new HeadlessOptions());

        Assert.Equal(("read_only", "NotEditable", GameTexts.ProfileInGame), Error(host, "set_fields", Move));
        Assert.Equal(("read_only", "NotEditable", GameTexts.ProfileInGame), Error(host, "save"));
        Assert.False(host.Session.HoldsLock);
    }

    /// <summary>When an editor has the mod open, the host takes no edits (section 5.4 of the MCP1 design). The host
    /// cannot tell the kind of the process with the lock. So the reason tells that it can be another oltool mcp serve,
    /// and names the agent server of an editor.</summary>
    [Fact]
    public void AModThatAnEditorHasOpenGivesReadOnlyWithTheServerOfTheEditor()
    {
        using var ws = SceneWorkspace.Create();
        var editor = ws.Session("act");

        using var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions());

        Assert.True(editor.HoldsLock);
        Assert.StartsWith("Another editor has mod 'act' open", host.NoEditReason);
        Assert.EndsWith("That process can also be another oltool mcp serve. When the process is an editor, you can use " +
                        "the agent server of that editor.", host.NoEditReason);
        Assert.Equal("read_only", Error(host, "set_fields", Move).Code);
    }

    /// <summary><c>--no-save</c> leaves out <c>save</c> and <c>export_mod</c> (section 6.2 of the MCP1 design). The edit
    /// tools stay.</summary>
    [Fact]
    public void NoSaveLeavesOutSaveAndExport()
    {
        using var ws = SceneWorkspace.Create();

        using var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { NoSave = true });

        Assert.Equal(AgentTools.All.Where(t => t.Name is not ("save" or "export_mod")), host.Tools);
        Assert.Contains(host.Tools, t => t.Name == "set_fields");
        Assert.Contains(host.Tools, t => t.Name == "publish_checklist");
    }

    /// <summary>A replay runs the edits on its profile and saves at a recorded save (section 6.2 of the MCP1 design).
    /// With <c>--preview</c>, the edits change only the data in memory, and the replay skips the save. So a later call
    /// can use the item of an earlier call, and the replay changes no file.</summary>
    [Fact]
    public void AReplaySavesAtARecordedSaveAndAPreviewReplayChangesNoFile()
    {
        using var ws = SceneWorkspace.Create();
        var before = TestWorkspace.Files(ws.ModFolder("act"));
        var log = $$$"""
            {"tool": "scene_create_zone", "arguments": {"system": "Li01", "position": [0, 0, 0], "nickname": "Zone_replay"}, "result": {"status": "ok"}}
            {"tool": "set_fields", "arguments": {"ref": "zone:Zone_replay", "fields": {"pos": [1, 2, 3]}}, "result": {"status": "ok"}}
            {"tool": "save", "arguments": {}, "result": {"status": "ok"}}
            {"tool": "set_fields", "arguments": {{{Move}}}, "result": {"status": "ok"}}
            """;

        var previewOutput = new StringWriter();
        string? previewDifference;
        bool dirty;
        using (var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false }))
        {
            previewDifference = AgentReplay.Run(host, new StringReader(log), previewOutput, preview: true);
            dirty = host.Session.IsDirty;
        }
        var afterPreview = TestWorkspace.Files(ws.ModFolder("act"));
        var output = new StringWriter();
        string? difference;
        using (var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false }))
            difference = AgentReplay.Run(host, new StringReader(log), output);

        Assert.True(previewDifference == null, previewDifference);
        Assert.True(dirty);
        Assert.Equal(before, afterPreview);
        var lines = previewOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => System.Text.Json.Nodes.JsonNode.Parse(l)!).ToList();
        Assert.Equal(["ok", "ok", "skipped", "ok"], lines.Select(l => (string?)l["result"]!["status"]));
        Assert.Equal("The replay with --preview does not run save, because the tool writes files.",
            (string?)lines[2]["reason"]);
        Assert.Null(difference);
        var patch = ws.ReadModPatch(SceneWorkspace.Li01Path);
        Assert.Contains("nickname = Zone_replay", patch);
        Assert.Contains("pos = 1, 2, 3", patch);
        Assert.DoesNotContain("pos = 10, 20, 30", patch);
        Assert.False(File.Exists(Recovery(ws)));
    }

    /// <summary>The prefab place and the start plan of the missions work in the host without a window (step 6 of MCP1-3).
    /// A host that only reads lists mission_start_plan, not mission_place_prefab, and its plan is the same.</summary>
    [Fact]
    public void ThePrefabPlaceAndTheStartPlanWorkInTheHostWithoutAWindow()
    {
        const string story = @"DATA\MISSIONS\M02\m02.ini";
        using var m = MissionEdits.Create(setup: ws => ws.WriteBase(story, StartPlanTests.Script));
        m.Session.Dispose();
        var script = Json("msn:" + MissionEdits.Script);
        var plan = $$"""{ "script": {{Json("msn:" + story)}}, "start": {{Json($"trg:{story}#t_kill")}} }""";

        JsonObject place, edited;
        using (var host = HeadlessHost.Open(m.Ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false }))
        {
            place = Ok(host, "mission_place_prefab",
                $$"""{ "script": {{script}}, "prefab": "prefab:builtin:spawnWave", "id": "ol_w1", "fields": { "ships": "ol_form" } }""");
            edited = Ok(host, "mission_start_plan", plan);
        }
        using var reader = HeadlessHost.OpenReadOnly(m.Ws.ProfilePath, "act");
        var read = Ok(reader, "mission_start_plan", plan);

        Assert.Equal("applied", (string?)place["status"]);
        Assert.Contains($"inst:{MissionEdits.Script}#ol_w1", place["adds"]!.AsArray().Select(a => (string?)a));
        Assert.Equal(("ready", "ready"), ((string?)edited["plan"]!["status"], (string?)read["plan"]!["status"]));
        Assert.Contains(reader.Tools, t => t.Name == "mission_start_plan");
        Assert.DoesNotContain(reader.Tools, t => t.Name == "mission_place_prefab");
    }

    /// <summary>The read tools of the voices are in the host without a window, also when it is read-only. They read
    /// the voices of the profile.</summary>
    [Fact]
    public void TheVoiceToolsReadTheVoicesInTheHostWithoutAWindow()
    {
        using var ws = AgentVoiceToolTests.Workspace();

        using var host = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");

        Assert.Contains(host.Tools, t => t.Name == "list_voices");
        Assert.Contains(host.Tools, t => t.Name == "get_voice");
        Assert.Equal(4, (int)Ok(host, "list_voices")["total"]!);
        var voice = Ok(host, "get_voice", """{ "voice": "voice:low_voice" }""");
        Assert.Equal(("lower_mod", "missing"), ((string?)voice["origin"]!["layer"], (string?)voice["bank_state"]));
        Assert.Equal(["low_line"], voice["lines"]!.AsArray().Select(l => (string?)l!["line"]));
    }

    /// <summary>The context of a space cutscene is in the host without a window, also when it is read-only. It reads
    /// the mission lines, the mission objects and the system objects of the profile.</summary>
    [Fact]
    public void TheSpaceContextWorksInTheHostWithoutAWindow()
    {
        using var ws = AgentSpaceContextTests.Install();

        using var host = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");

        Assert.Contains(host.Tools, t => t.Name == "get_space_context");
        var context = Ok(host, "get_space_context", $$"""{ "cutscene": {{Json("thn:" + PointRefsTests.ScriptA)}} }""");
        Assert.Equal(("zz_escort", "relocate"), ((string?)context["anchor"]!["name"], (string?)context["anchor"]!["start_rule"]));
        Assert.Equal(4, context["mission_objects"]!.AsArray().Count);
        Assert.Equal("obj:zz02_near", (string?)context["system_objects"]![0]!["ref"]);
    }

    /// <summary>The host without a window reads a file of the import folder next to the profile and adds it as a comm
    /// line, with the decoder and the bank writer of the engine. After a save, a new session plays the line from the
    /// bank.</summary>
    [Fact]
    public void AVoiceLineWithAudioGoesIntoTheBankInTheHostWithoutAWindow()
    {
        using var ws = AgentVoiceToolTests.Workspace();
        var folder = Path.Combine(Path.GetDirectoryName(ws.ProfilePath)!, "import", "audio");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "vane_01.ogg"), AudioSamples.Ogg);

        JsonObject line, saved;
        using (var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false }))
        {
            Ok(host, "voice_create", """{ "nickname": "act_vane" }""");
            line = Ok(host, "voice_add_line", """{ "voice": "act_vane", "audio_file": "vane_01.ogg" }""");
            saved = Ok(host, "save");
        }
        using var reader = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");
        var voice = Ok(reader, "get_voice", """{ "voice": "act_vane" }""");

        Assert.Equal(("comm:act_vane/act_vane_01", 48000, 1),
            ((string?)line["line"], (int)line["audio"]!["input_rate"]!, (int)line["audio"]!["input_channels"]!));
        Assert.True((bool)saved["saved"]!, saved.ToJsonString());
        Assert.Equal(("active_mod", "ok"), ((string?)voice["origin"]!["layer"], (string?)voice["bank_state"]));
        var row = voice["lines"]!.AsArray().Single()!;
        Assert.Equal(("act_vane_01", "ok"), ((string?)row["line"], (string?)row["audio"]));
        Assert.Equal((double)line["audio"]!["seconds"]!, (double)row["seconds"]!, 2);
    }

    /// <summary>The host without a window makes a base scene with its new character and its Act_AddRTC line. After a
    /// save, a new session reads the scene, its spots and the line that adds it.</summary>
    [Fact]
    public void ABaseSceneGoesIntoTheModInTheHostWithoutAWindow()
    {
        using var ws = BaseSceneWorkspace.Create(scene: null);
        const string reference = @"list:base_scene/MISSIONS\act\SCENES\ol_bar_meet.ini";
        var request = $$"""
            {
                "name": "ol_bar_meet", "base": "Ol01_01_Base", "room": "Bar",
                "cutscene": {{Json("thn:" + BaseSceneWorkspace.CutscenePath)}},
                "characters": [ { "actor": "juni", "costume": "ol_costume", "spot": "Zs/NPC/Bar/01/A/Stand" } ],
                "add_to": {{Json($"trg:{BaseSceneWorkspace.MissionPath}#tr_space")}}
            }
            """;

        JsonObject created, saved;
        using (var host = HeadlessHost.Open(ws.ProfilePath, "act", new HeadlessOptions { WritesRecovery = false }))
        {
            Assert.Contains(host.Tools, t => t.Name == "base_scene_create");
            created = Ok(host, "base_scene_create", request);
            saved = Ok(host, "save");
        }
        using var reader = HeadlessHost.OpenReadOnly(ws.ProfilePath, "act");
        var scene = Ok(reader, "get_item", $$"""{ "ref": {{Json(reference)}} }""")["base_scene"]!;

        Assert.Equal(reference, (string?)created["adds"]![0]);
        Assert.True((bool)saved["saved"]!, saved.ToJsonString());
        Assert.Equal(("active_mod", false), ((string?)scene["origin"]!["layer"], (bool)scene["origin"]!["unsaved"]!));
        Assert.Equal(("ol_bar_meet_juni", "Zs/NPC/Bar/01/A/Stand"),
            ((string?)scene["characters"]![0]!["npc"], (string?)scene["characters"]![0]!["spot"]));
        Assert.Equal(BaseSceneWorkspace.BarSpots, scene["room_spots"]!.AsArray().Select(s => (string?)s));
        Assert.Equal("Act_AddRTC", (string?)scene["mission_lines"]!.AsArray().Single()!["key"]);
    }
}
