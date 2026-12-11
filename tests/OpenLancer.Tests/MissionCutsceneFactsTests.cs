using System;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The cache of the cutscene facts of the mission lines (see <see cref="EditSession.MissionCutsceneFacts"/>, #104). A
/// mission edit that changes no input of the facts keeps them. Each change of an input makes them again. The inputs
/// are a line that names a script, the script of a line, a script file, and the cutscenes that the active mod changes.
/// </summary>
public sealed class MissionCutsceneFactsTests : IDisposable
{
    private const string Flyby = @"DATA\MISSIONS\MX01\flyby.thn";
    private const string Other = @"DATA\MISSIONS\MX01\other.thn";
    private const string OtherLine = @"missions\mx01\other.thn";
    private const string NewScript = @"DATA\MODS\act\CUTSCENES\ol_fly.thn";
    private const string Monitor = """{ entity_name = "Monitor", type = MONITOR }""";
    private const string Camera = """{ entity_name = "Cam", type = CAMERA }""";

    private readonly TestWorkspace ws;
    private readonly EditSession session;

    /// <summary>A mission whose trigger t1 plays the script flyby in space, and a trigger t2 without a cutscene
    /// line. The base game has flyby with one MONITOR and the script other without a MONITOR.</summary>
    public MissionCutsceneFactsTests()
    {
        ws = SpaceScenesTests.Install("""
            [Trigger]
            nickname = t1
            system = Zz02
            Cnd_True = no_params
            Act_CallThorn = missions\mx01\flyby.thn

            [Trigger]
            nickname = t2
            system = Zz02
            Cnd_True = no_params
            """);
        ws.WriteBase(Flyby, Script(Monitor, Camera));
        ws.WriteBase(Other, Script(Camera));
        session = ws.Session("act");
    }

    public void Dispose() => ws.Dispose();

    /// <summary>
    /// Mission edits that name no script keep the facts and the mission world. The edits are a new line in a trigger
    /// without a cutscene line and a new line in the trigger of the cutscene line. Their undo and redo keep them too.
    /// The first edit of the mission file adds the file to the files that a command changed, so the facts come again
    /// one time.
    /// </summary>
    [Fact]
    public void AMissionEditThatChangesNoInputOfTheFactsKeepsThem()
    {
        var facts = session.MissionCutsceneFacts;
        var builds = FirstEdit();
        var world = session.Missions.WorldNow();

        Apply(new AddAction(T("t2"), LineSpec.Raw("Act_ChangeState", "SUCCEED")));
        Assert.Equal(builds, Builds());
        Apply(new AddAction(T("t1"), LineSpec.Raw("Act_ActTrig", "t2")));
        Assert.Equal(builds, Builds());
        session.Undo();
        Assert.Equal(builds, Builds());
        session.Redo();

        Assert.Equal(builds, Builds());
        Assert.Same(facts, session.MissionCutsceneFacts);
        Assert.Same(world, session.Missions.WorldNow());
    }

    /// <summary>A new <c>Act_CallThorn</c> line gives the facts of its script at once, and its undo removes
    /// them.</summary>
    [Fact]
    public void AnAddAndAnUndoOfACutsceneLineMakeTheFactsAgain()
    {
        var builds = FirstEdit();

        Apply(new AddAction(T("t2"), LineSpec.Raw("Act_CallThorn", OtherLine)));

        AssertScripts(Flyby, Other);
        Assert.Equal(0, session.MissionCutsceneFacts[Other].Monitors);
        Assert.Equal(builds + 1, session.MissionCutsceneFactsBuilds);
        session.Undo();
        AssertScripts(Flyby);
        Assert.Equal(builds + 2, session.MissionCutsceneFactsBuilds);
    }

    /// <summary>A line that names another script gives the facts of the other script.</summary>
    [Fact]
    public void AChangeOfTheScriptOfALineMakesTheFactsAgain()
    {
        FirstEdit();

        SetLines("t1", "Act_CallThorn", OtherLine);

        AssertScripts(Other);
    }

    /// <summary>A line that is not an <c>Act_CallThorn</c> line and names the script makes the game play it in a room
    /// too. So the script does not play only in space any more.</summary>
    [Fact]
    public void ALineThatPlaysTheScriptInARoomMakesTheFactsAgain()
    {
        FirstEdit();
        Assert.True(session.MissionCutsceneFacts[Flyby].OnlyInSpace);

        SetLines("t2", "Act_AddAmbient", @"missions\mx01\flyby.thn, zz02_01_bar, Zz02_01_Base");

        Assert.False(session.MissionCutsceneFacts[Flyby].OnlyInSpace);
    }

    /// <summary>The first edit of a file adds it to the files whose lines of W count. So a new line in that edit gives
    /// the facts of its script.</summary>
    [Fact]
    public void TheFirstEditOfAFileMakesTheFactsAgain()
    {
        AssertScripts(Flyby);

        SetLines("t2", "Act_CallThorn", OtherLine);

        AssertScripts(Flyby, Other);
    }

    /// <summary>An edit of a script, its undo and its redo each give the facts of the script in W.</summary>
    [Fact]
    public void AnEditOfAScriptMakesTheFactsAgain()
    {
        FirstEdit();
        var monitor = session.Cutscene(Flyby)!.EntityNamed("Monitor")!;
        session.Execute(ThnEdits.Delete(new ThnRef(Flyby, ThnElementKind.Entity, monitor.Id)));
        Assert.Equal(0, session.MissionCutsceneFacts[Flyby].Monitors);

        session.Undo();
        Assert.Equal(1, session.MissionCutsceneFacts[Flyby].Monitors);
        session.Redo();
        Assert.Equal(0, session.MissionCutsceneFacts[Flyby].Monitors);
    }

    /// <summary>A line can name a script file before it exists. The new file gives the facts of the script, its delete
    /// removes them, and the undo of the delete gives them again.</summary>
    [Fact]
    public void ANewAndADeletedScriptFileMakeTheFactsAgain()
    {
        FirstEdit();
        SetLines("t2", "Act_CallThorn", @"MODS\act\CUTSCENES\ol_fly.thn");
        AssertScripts(Flyby);

        session.Execute(ThnEdits.NewCutscene(NewScript, ThnScripts.Evaluate(Script(Camera))));
        AssertScripts(Flyby, NewScript);
        session.Execute(ThnEdits.DeleteCutscene(NewScript));
        AssertScripts(Flyby);
        session.Undo();
        AssertScripts(Flyby, NewScript);
    }

    /// <summary>The script of the base game becomes a script of the active mod at the commit of a batch that edits
    /// it. The facts read the batch before its commit, and the commit does not change W.</summary>
    [Fact]
    public void TheCommitOfABatchThatEditsAScriptMakesTheFactsAgain()
    {
        FirstEdit();
        Assert.False(session.MissionCutsceneFacts[Flyby].OwnLayer);
        var monitor = session.Cutscene(Flyby)!.EntityNamed("Monitor")!;
        var batch = session.BeginBatch();
        batch.Run(ThnEdits.Delete(new ThnRef(Flyby, ThnElementKind.Entity, monitor.Id)));
        Assert.Equal(0, session.MissionCutsceneFacts[Flyby].Monitors);

        batch.Commit();

        Assert.True(session.MissionCutsceneFacts[Flyby].OwnLayer);
    }

    /// <summary>A batch can add a cutscene line to a file that no command changed. The facts read the line while the
    /// batch is open. After the cancel of the batch, the lines of the file come from the edit view again. So the
    /// script of the line goes out of the facts.</summary>
    [Fact]
    public void TheCancelOfABatchThatAddsACutsceneLineMakesTheFactsAgain()
    {
        AssertScripts(Flyby);
        var batch = session.BeginBatch();
        batch.Run(Lines("t2", "Act_CallThorn", OtherLine));
        AssertScripts(Flyby, Other);

        batch.Cancel();

        AssertScripts(Flyby);
    }

    /// <summary>
    /// A save gives a new edit view, new documents and a new active mod. The facts come again one time at the save,
    /// with the script of the saved line. A mission edit after the save that names no script keeps them. The undo of
    /// the line after the save removes the script.
    /// </summary>
    [Fact]
    public void ASaveAfterACutsceneLineEditKeepsTheFactsOfW()
    {
        SetLines("t2", "Act_CallThorn", OtherLine);
        var builds = Builds();
        AssertScripts(Flyby, Other);

        Assert.True(session.Save().Saved);
        AssertScripts(Flyby, Other);
        Assert.Equal(builds + 1, session.MissionCutsceneFactsBuilds);
        Apply(new AddAction(T("t2"), LineSpec.Raw("Act_ActTrig", "t1")));
        Assert.Equal(builds + 1, Builds());

        session.Undo();
        session.Undo();

        AssertScripts(Flyby);
    }

    /// <summary>The first edit of the mission file, which names no script. Gives the number of builds of the facts
    /// after it.</summary>
    private int FirstEdit()
    {
        Apply(new AddAction(T("t2"), LineSpec.Raw("Act_ActTrig", "t1")));
        return Builds();
    }

    /// <summary>The number of builds of the facts after a read of the facts.</summary>
    private int Builds()
    {
        _ = session.MissionCutsceneFacts;
        return session.MissionCutsceneFactsBuilds;
    }

    /// <summary>Asserts the scripts that the facts have, in path order. A path compares without letter case, as the
    /// facts do.</summary>
    private void AssertScripts(params string[] expected) =>
        Assert.Equal(expected, session.MissionCutsceneFacts.Keys.Order(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

    private static TriggerRef T(string trigger) => new(SpaceScenesTests.MissionPath, trigger);

    private void Apply(MissionCommand command) =>
        Assert.Equal(EditStatus.Applied, session.Missions.Apply(command).Status);

    private void SetLines(string trigger, string key, params string[] lines) =>
        session.Execute(Lines(trigger, key, lines));

    /// <summary>The command that sets the lines of a key in a trigger of the mission, without the mission
    /// guard.</summary>
    private static EditCommand Lines(string trigger, string key, params string[] lines) =>
        Raw(EditCommand.SetLinesFromText(
            new SectionRef(SpaceScenesTests.MissionPath, new SectionIdentity("Trigger", trigger)), key, lines));

    private static string Script(params string[] entities) =>
        $"duration = 10\nentities = {{\n{string.Join(",\n", entities)}\n}}\nevents = {{}}\n";
}
