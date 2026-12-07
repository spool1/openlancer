using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Prefabs;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The rename and the delete of a new cutscene file of the active mod (section C.7 of the space cutscene design, owner
/// decision O5). Unity is the model: a rename keeps the references, and a delete leaves "Missing" references. A rename
/// changes the lines of the active mod in the same Undo step. A line of the lower layer keeps the old path, so the
/// rename asks first. A delete with a line asks first too. Only a script with the state "New here" can change.
/// </summary>
public sealed class CutsceneFilesTests
{
    internal const string Flyby = @"DATA\MODS\act\CUTSCENES\flyby.thn";
    internal const string Renamed = @"DATA\MODS\act\CUTSCENES\flyby_2.thn";
    internal const string FlybyValue = @"MODS\act\CUTSCENES\flyby.thn";
    private const string RenamedValue = @"MODS\act\CUTSCENES\flyby_2.thn";
    private const string BasePath = @"DATA\UNIVERSE\SYSTEMS\ZZ02\BASES\zz02_01_base.ini";
    internal const string BarPath = @"DATA\UNIVERSE\SYSTEMS\ZZ02\BASES\ROOMS\zz02_01_bar.ini";
    internal const string DeckPath = @"DATA\UNIVERSE\SYSTEMS\ZZ02\BASES\ROOMS\zz02_01_deck.ini";
    internal const string Trigger = "[Trigger]\nnickname = t1\nsystem = Zz02\n";

    private static readonly SectionRef BarInfo = new(BarPath, new SectionIdentity("Room_Info", null));
    private static readonly SectionRef DeckInfo = new(DeckPath, new SectionIdentity("Room_Info", null));
    private static readonly SectionRef T1 = new(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t1"));
    private static readonly SectionRef T2 = new(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "t2"));

    /// <summary>
    /// The small install of <see cref="SpaceScenesTests.Install"/> with the rooms Bar and Deck of the base
    /// Zz02_01_Base. The Bar has a room script of the base game. The Deck has the line <paramref name="deck"/>.
    /// </summary>
    internal static TestWorkspace Install(string mission = Trigger, string deck = "")
    {
        var ws = SpaceScenesTests.Install(mission);
        ws.WriteBase(BasePath, "[Room]\nnickname = Zz02_01_Bar\nfile = Universe\\Systems\\Zz02\\Bases\\Rooms\\zz02_01_bar.ini\n" +
                               "[Room]\nnickname = Zz02_01_Deck\nfile = Universe\\Systems\\Zz02\\Bases\\Rooms\\zz02_01_deck.ini\n");
        ws.WriteBase(BarPath, "[Room_Info]\nset_script = Scripts\\x.thn\n");
        ws.WriteBase(DeckPath, "[Room_Info]\n" + deck);
        ws.WriteBase(ThnSessions.ScriptPath, ThnSessions.Script);
        return ws;
    }

    /// <summary>Makes the new space cutscene flyby of the active mod.</summary>
    internal static void NewFlyby(EditSession session) =>
        session.Execute(ThnEdits.NewCutscene(Flyby, ThnTemplates.NewSpaceScript()));

    /// <summary>Adds the lines of the active mod that name flyby: an <c>Act_CallThorn</c> line in t1 and the room script
    /// of the Bar.</summary>
    internal static void AddLines(EditSession session)
    {
        session.Execute(MissionTestData.Raw(EditCommand.SetLinesFromText(T1, "Act_CallThorn", [@"mods\act\cutscenes\flyby.thn"])));
        session.Execute(EditCommand.SetLinesFromText(BarInfo, "set_script", [FlybyValue]));
    }

    /// <summary>The values of each line of a key in a file of W, one text for each line.</summary>
    private static List<string> Values(EditSession session, string path, string key) =>
    [
        .. session.WorkingSections(path)!.SelectMany(s => s)
            .Where(e => e.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(e => string.Join(", ", e.Select(v => v.ToString()))),
    ];

    private static string Text(EditSession session, string path) => ThnWriter.Write(session.Cutscene(path)!.ToGlobals());

    /// <summary>
    /// A rename moves the script to the new name in one Undo step. The mission line and the room line of the active mod
    /// get the new path. The rename asks nothing. One undo puts back the script and both lines.
    /// </summary>
    [Fact]
    public void ARenameChangesTheMissionLineAndTheRoomLineInOneUndoStep()
    {
        using var ws = Install();
        var session = ws.Session("act");
        NewFlyby(session);
        AddLines(session);
        var script = Text(session, Flyby);

        var plan = CutsceneFiles.Rename(session, Flyby, " flyby_2 ");
        session.Execute(plan.Command!);

        Assert.Equal(("Rename cutscene flyby to flyby_2", false), (plan.Label, plan.NeedsConfirmation));
        Assert.Equal([Flyby], plan.Scripts);
        Assert.Equal(Renamed, plan.NewPath);
        Assert.Equal([BarInfo, T1], plan.Changes);
        Assert.Empty(plan.Missing);
        Assert.Empty(plan.MissionMissing);
        Assert.Null(session.Cutscene(Flyby));
        Assert.Equal(script, Text(session, Renamed));
        Assert.Equal((ThnFileKind?)ThnFileKind.NewHere, session.CutsceneKind(Renamed));
        Assert.Equal([RenamedValue], Values(session, SpaceScenesTests.MissionPath, "Act_CallThorn"));
        Assert.Equal([RenamedValue], Values(session, BarPath, "set_script"));
        Assert.Equal(plan.Label, session.UndoLabel);
        Assert.Equal(ThnScriptKind.Space, session.CutsceneScriptKind(Renamed));

        session.Undo();

        Assert.Equal(script, Text(session, Flyby));
        Assert.Null(session.Cutscene(Renamed));
        Assert.Equal([@"mods\act\cutscenes\flyby.thn"], Values(session, SpaceScenesTests.MissionPath, "Act_CallThorn"));
        Assert.Equal([FlybyValue], Values(session, BarPath, "set_script"));
    }

    /// <summary>
    /// The script plays from a linked instance of the built-in prefab spaceCutscene, as mission_add_space_cutscene makes
    /// it. A rename gives the field file of the instance the new path, and the instance compiles again. Decision D676
    /// tells that a field value goes to the instance. Before the fix, the rename refused, because a member line does not change by
    /// hand. The instance stays linked with no hand edit, and one undo puts back the field and the line.
    /// </summary>
    [Fact]
    public void ARenameOfAScriptThatALinkedInstancePlaysChangesTheFieldOfTheInstance()
    {
        using var ws = Install();
        var session = ws.Session("act");
        NewFlyby(session);
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(new PlacePrefabInstance(
            new ScriptRef(SpaceScenesTests.MissionPath), PrefabRef.BuiltinOf(SpaceCutscenePrefabs.Plain))
        {
            Id = "fly", Values = [new PrefabFieldInput("file", [FlybyValue])],
        }).Status);
        var play = new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", "fly_play"));

        var plan = CutsceneFiles.Rename(session, Flyby, "flyby_2");
        session.Execute(plan.Command!);

        Assert.False(plan.NeedsConfirmation);
        Assert.Equal([play], plan.Changes);
        Assert.Equal([$"{RenamedValue}, Player"], Values(session, SpaceScenesTests.MissionPath, "Act_CallThorn"));
        Assert.Equal([RenamedValue], FileField(session));
        Assert.DoesNotContain(session.Missions.Model(SpaceScenesTests.MissionPath).Problems, p => p.Rule == "P01");

        session.Undo();

        Assert.Equal([$"{FlybyValue}, Player"], Values(session, SpaceScenesTests.MissionPath, "Act_CallThorn"));
        Assert.Equal([FlybyValue], FileField(session));
    }

    /// <summary>The rows of the per-instance field file of the instance fly.</summary>
    private static IReadOnlyList<string> FileField(EditSession session) =>
        session.Missions.Graph(SpaceScenesTests.MissionPath).Instance("fly")!.Values.Single(v => v.Field == "file").Rows;

    /// <summary>
    /// A mission line and a room line of the lower layer keep the old path, so they show "Missing" and the rename asks
    /// first. The lines of the active mod still change. A delete with lines asks first, and each line shows "Missing".
    /// </summary>
    [Fact]
    public void ALineOfTheLowerLayerKeepsTheOldPathAndTheRenameAsks()
    {
        using var ws = Install(Trigger + "[Trigger]\nnickname = t2\nsystem = Zz02\nAct_CallThorn = " + FlybyValue + "\n",
            deck: $"set_script = {FlybyValue}\n");
        var session = ws.Session("act");
        NewFlyby(session);
        AddLines(session);

        var plan = CutsceneFiles.Rename(session, Flyby, "flyby_2");
        session.Execute(plan.Command!);

        Assert.True(plan.NeedsConfirmation);
        Assert.Equal([BarInfo, T1], plan.Changes);
        var room = Assert.Single(plan.Missing);
        Assert.Equal((DeckInfo, "set_script", true), (room.Reference.Section, room.Reference.Key, room.BlocksSave));
        Assert.StartsWith("The active mod does not change a line of the lower layer", room.Consequence);
        var mission = Assert.Single(plan.MissionMissing);
        Assert.Equal(("Act_CallThorn", true), (mission.Key, mission.BlocksSave));
        Assert.Contains("#t2", mission.Ref);
        Assert.Equal([RenamedValue, FlybyValue], Values(session, SpaceScenesTests.MissionPath, "Act_CallThorn"));
        Assert.Equal([FlybyValue], Values(session, DeckPath, "set_script"));
        Assert.Equal([RenamedValue], Values(session, BarPath, "set_script"));

        var delete = CutsceneFiles.Delete(session, [Renamed]);

        Assert.True(delete.NeedsConfirmation);
        Assert.Equal((BarInfo, true), (Assert.Single(delete.Missing).Reference.Section, delete.Missing[0].BlocksSave));
        var gone = Assert.Single(delete.MissionMissing);
        Assert.Equal("The game plays no cutscene for this line, because the file is gone.", gone.Consequence);
        Assert.Contains("#t1", gone.Ref);
    }

    /// <summary>A line that the editor cannot change keeps the old path too, for example a line of a file that the active
    /// mod replaces with a whole file. It shows "Missing" with the reason, and the rename asks first.</summary>
    [Fact]
    public void ALineThatTheEditorCannotChangeKeepsTheOldPathAndTheRenameAsks()
    {
        using var ws = Install();
        ws.Mod("act", new Dictionary<string, string> { [@"files\" + DeckPath] = $"[Room_Info]\nset_script = {FlybyValue}\n" });
        var session = ws.Session("act");
        NewFlyby(session);

        var plan = CutsceneFiles.Rename(session, Flyby, "flyby_2");
        session.Execute(plan.Command!);

        Assert.True(plan.NeedsConfirmation);
        Assert.Empty(plan.Changes);
        var kept = Assert.Single(plan.Missing);
        Assert.Equal((DeckInfo, true), (kept.Reference.Section, kept.BlocksSave));
        Assert.StartsWith("The editor cannot change this line: The active mod 'act' replaces", kept.Consequence);
        Assert.EndsWith("The line keeps the old path, so the game does not find the cutscene of this line.", kept.Consequence);
        Assert.Equal([FlybyValue], Values(session, DeckPath, "set_script"));
    }

    /// <summary>
    /// A delete removes the script in one Undo step. Each line that names it keeps the path and shows "Missing", so the
    /// save stops at the lines of the active mod. One undo gives the script back, and the save then passes.
    /// </summary>
    [Fact]
    public void ADeleteWithLinesAsksAndTheSaveStopsAtTheMissingLines()
    {
        using var ws = Install();
        var session = ws.Session("act");
        NewFlyby(session);
        AddLines(session);
        var script = Text(session, Flyby);
        Assert.True(session.Save().Saved);

        var plan = CutsceneFiles.Delete(session, [Flyby, Flyby.ToLowerInvariant()]);
        session.Execute(plan.Command!);

        Assert.Equal(("Delete cutscene flyby", true), (plan.Label, plan.NeedsConfirmation));
        Assert.Equal([Flyby], plan.Scripts);
        Assert.Null(session.Cutscene(Flyby));
        Assert.Equal([FlybyValue], Values(session, BarPath, "set_script"));
        var refused = session.Save();
        Assert.False(refused.Saved);
        Assert.Contains(refused.Problems, p => p.Severity == DiagnosticSeverity.Error && p.Target == BarInfo);
        Assert.Contains(refused.Problems, p => p.Severity == DiagnosticSeverity.Error && p.Target == T1);

        session.Undo();

        Assert.Equal(script, Text(session, Flyby));
        Assert.True(session.Save().Saved);
    }

    /// <summary>A delete without lines asks nothing. A delete of two scripts is one Undo step with the label "and 1
    /// more".</summary>
    [Fact]
    public void ADeleteOfTwoScriptsWithoutLinesAsksNothing()
    {
        using var ws = Install();
        var session = ws.Session("act");
        NewFlyby(session);
        session.Execute(ThnEdits.NewCutscene(Renamed, ThnTemplates.NewScript()));

        var plan = CutsceneFiles.Delete(session, [Flyby, Renamed]);
        session.Execute(plan.Command!);

        Assert.Equal(("Delete cutscene flyby and 1 more", false), (plan.Label, plan.NeedsConfirmation));
        Assert.Null(session.Cutscene(Flyby));
        Assert.Null(session.Cutscene(Renamed));
        session.Undo();
        Assert.NotNull(session.Cutscene(Flyby));
        Assert.NotNull(session.Cutscene(Renamed));
    }

    /// <summary>
    /// A retail script, a patch of the active mod and a script of a lower mod refuse a rename and a delete with
    /// NotNewCutscene. The text names the state of the script, and a patch also gets the hint to use Revert. Nothing
    /// changes.
    /// </summary>
    [Fact]
    public void ARetailScriptAPatchAndAScriptOfALowerModRefuse()
    {
        const string lowScript = @"DATA\MODS\low\CUTSCENES\low.thn";
        using var ws = ThnSessions.Workspace(lowFiles: new Dictionary<string, string> { [@"files\" + lowScript] = ThnSessions.Script });
        var session = ws.Session("act");

        var retail = CutsceneFiles.Rename(session, ThnSessions.ScriptPath, "y");
        var lower = CutsceneFiles.Delete(session, [lowScript]);
        session.Execute(ThnEdits.SetDuration(ThnSessions.ScriptPath, 9));
        Assert.True(session.Save().Saved);
        var patched = CutsceneFiles.Delete(session, [ThnSessions.ScriptPath]);

        Assert.All([retail, lower, patched], p => Assert.Equal((false, CutsceneFiles.NotNewCutscene),
            (p.CanRun, Assert.Single(p.Refusals).Rule)));
        Assert.Equal("The editor renames and deletes only a new cutscene of the active mod. The state of this cutscene " +
                     "is 'Retail'.", retail.Refusals[0].Message);
        Assert.EndsWith("is 'Changed by a lower mod'.", lower.Refusals[0].Message);
        Assert.EndsWith("is 'Patched here'. Use Revert to remove the patch of the active mod.", patched.Refusals[0].Message);
        Assert.All([retail, lower, patched], p => Assert.Empty(SteLint.Problems(p.Refusals[0].Message)));
        Assert.NotNull(session.Cutscene(lowScript));
        Assert.False(session.IsDirty);
    }

    /// <summary>
    /// A new name must give a path of a new cutscene. The same name in another letter case, a name with other
    /// characters and a path in use refuse with their detail codes. A space script must also fit the path buffer of a
    /// mission line (rule M12). A room script can have the same long name. Nothing changes.
    /// </summary>
    [Fact]
    public void ANewNameThatGivesNoPathOfANewCutsceneRefuses()
    {
        using var ws = Install();
        var session = ws.Session("act");
        NewFlyby(session);
        session.Execute(ThnEdits.NewCutscene(Renamed, ThnTemplates.NewScript()));
        var revision = session.Revision;
        var longName = new string('a', 30);

        Assert.Equal(MissionErrors.NameInvalid, Assert.Single(CutsceneFiles.Rename(session, Flyby, "FLYBY").Refusals).Rule);
        Assert.Equal(MissionErrors.NameInvalid, Assert.Single(CutsceneFiles.Rename(session, Flyby, "fly by").Refusals).Rule);
        Assert.Equal(MissionErrors.NameInvalid, Assert.Single(CutsceneFiles.Rename(session, Flyby, "").Refusals).Rule);
        Assert.Equal(MissionErrors.PathInUse, Assert.Single(CutsceneFiles.Rename(session, Flyby, "flyby_2").Refusals).Rule);
        var space = Assert.Single(CutsceneFiles.Rename(session, Flyby, longName).Refusals);
        Assert.Equal(CutsceneCommands.PathLength, space.Rule);
        Assert.Contains($"'MODS\\act\\CUTSCENES\\{longName}.thn' has", space.Message);
        Assert.True(CutsceneFiles.Rename(session, Renamed, longName).CanRun);
        Assert.Equal(revision, session.Revision);
    }

    /// <summary>
    /// A save after a rename writes the new file and deletes the old one. A save after the undo gives the old file back
    /// and deletes the new one.
    /// </summary>
    [Fact]
    public void TheSaveWritesTheNewFileAndRemovesTheOldOne()
    {
        using var ws = Install();
        var session = ws.Session("act");
        NewFlyby(session);
        Assert.True(session.Save().Saved);
        var old = Path.Combine(ws.ModFolder("act"), @"files\" + Flyby);
        var renamed = Path.Combine(ws.ModFolder("act"), @"files\" + Renamed);
        var bytes = File.ReadAllBytes(old);

        session.Execute(CutsceneFiles.Rename(session, Flyby, "flyby_2").Command!);
        Assert.True(session.Save().Saved);

        Assert.False(File.Exists(old));
        Assert.Equal(bytes, File.ReadAllBytes(renamed));
        Assert.Equal((ThnFileKind?)ThnFileKind.NewHere, session.CutsceneKind(Renamed));

        session.Undo();
        Assert.True(session.Save().Saved);

        Assert.Equal(bytes, File.ReadAllBytes(old));
        Assert.False(File.Exists(renamed));
    }
}
