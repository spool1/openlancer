using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Thn;
using Xunit;
using static OpenLancer.Tests.MissionTestData;

namespace OpenLancer.Tests;

/// <summary>
/// The checks of each <c>Act_CallThorn</c> line in its mission (section D of the space cutscene design, tests H.1
/// items 7 and 8): an anchor without a main_object entity in the script, an anchor that no trigger before the line
/// spawns, and a camera that comes back before the end of the shot. All three are warnings, also on a line that names
/// a script that the active mod does not change.
/// </summary>
public sealed partial class MissionChecksTests
{
    /// <summary>The mission objects of the tests of the line checks: two ships, a formation that takes the second ship,
    /// and a label of the first ship.</summary>
    private const string LineCast = """
        [MsnShip]
        nickname = zz_escort
        label = zz_wing

        [MsnShip]
        nickname = zz_pirate

        [MsnFormation]
        nickname = zz_form
        ship = zz_pirate

        """;

    /// <summary>The facts of a script of the base game that the active mod does not change, with a main_object entity
    /// and a length of 10 s. A property, because the static fields of the parts of a partial class start in no fixed
    /// order.</summary>
    private static SpaceScriptFacts Unchanged => WithView with { MainObject = true, OwnLayer = false };

    /// <summary>The problems of the line checks of triggers after the cast, with the facts of the script of the line,
    /// or with a script that the world does not know.</summary>
    private static List<Diagnostic> CheckLines(string triggers, SpaceScriptFacts? facts = null)
    {
        var cutscenes = new Dictionary<string, SpaceScriptFacts>(VfsPath.Comparer);
        if (facts != null)
            cutscenes[FlybyPath] = facts;
        var world = World(new() { [MissionValueKind.SystemObject] = ["zz01_station"] }, @"MISSIONS\MX01\flyby.thn")
            .WithCutscenes(cutscenes);
        return Check(With(LineCast + triggers), world).Where(p => p.Rule is "SC03" or "SC04" or "G07").ToList();
    }

    /// <summary>A trigger <c>t2</c> that plays the flyby with a value after the path, and nothing else.</summary>
    private static string Play(string values) =>
        $"[Trigger]\nnickname = t2\nCnd_True = no_params\nAct_SpawnShip = zz_escort\nAct_CallThorn = {FlybyLine}{values}\n";

    /// <summary>An anchor other than Player and a script without a main_object entity give a warning on the line. The
    /// script of the line is a script of the base game, so the warning does not need a script of the active mod.</summary>
    [Fact]
    public void SC03AnAnchorWithoutAMainObjectEntityGivesAWarning()
    {
        var problem = Assert.Single(CheckLines(Play(", zz_escort"), Unchanged with { MainObject = false }));

        Assert.Equal(("SC03", DiagnosticSeverity.Warning, "Act_CallThorn", 3),
            (problem.Rule, problem.Severity, problem.Key, problem.EntryIndex));
        Assert.Equal(new SectionIdentity("Trigger", "t2"), problem.Target!.Id);
        Assert.Equal($"SC03|t2|{FlybyLine}", problem.Subject);
        Assert.Equal("Trigger 't2' plays cutscene 'flyby' with the anchor 'zz_escort', but no entity of the cutscene has " +
                     "the user property main_object. Nothing in the cutscene follows 'zz_escort'. Add the property to a " +
                     "MARKER, or place the cameras at system positions only.", problem.Message);
        Assert.Empty(CheckLines(Play(", zz_escort"), Unchanged));
        Assert.Empty(CheckLines(Play(", zz_escort")));
    }

    /// <summary>A line whose anchor is Player gives no warning for a script without a main_object entity: a line
    /// without value 1, a line that names Player in any letter case, and a line with a position.</summary>
    [Fact]
    public void SC03APlayerAnchorGivesNoWarning()
    {
        var facts = Unchanged with { MainObject = false };

        Assert.Empty(CheckLines(Play(""), facts));
        Assert.Empty(CheckLines(Play(", player"), facts));
        Assert.Empty(CheckLines(Play(", 100, 0, 0"), facts));
    }

    /// <summary>A ship that no trigger before the line spawns gives a warning on the line. The check reads only the
    /// mission, so a script that the world does not know gets it too.</summary>
    [Fact]
    public void SC04AnAnchorThatNoTriggerBeforeTheLineSpawnsGivesAWarning()
    {
        var problem = Assert.Single(CheckLines(Play(", zz_pirate"), Unchanged));

        Assert.Equal(("SC04", DiagnosticSeverity.Warning, 3), (problem.Rule, problem.Severity, problem.EntryIndex));
        Assert.Equal($"SC04|t2|{FlybyLine}", problem.Subject);
        Assert.Equal("Trigger 't2' plays cutscene 'flyby' with the anchor 'zz_pirate', but no trigger before it spawns " +
                     "'zz_pirate'. When the anchor is not in space, the game shows no cutscene. Spawn 'zz_pirate' in " +
                     "'t2' or in a trigger that runs before it.", problem.Message);
        Assert.Equal("SC04", Assert.Single(CheckLines(Play(", zz_pirate"))).Rule);
    }

    /// <summary>A spawn line in a trigger that only the trigger of the line starts, directly or through another
    /// trigger, runs after the line. So the anchor is not in space when the line plays.</summary>
    [Fact]
    public void SC04ASpawnOnlyAfterTheLineGivesAWarning()
    {
        const string later = """
            [Trigger]
            nickname = t_next
            Cnd_True = no_params
            Act_ActTrig = t_late

            [Trigger]
            nickname = t_late
            Cnd_Timer = 2
            Act_SpawnShip = zz_pirate

            """;

        var problems = CheckLines(Play(", zz_pirate") + "Act_ActTrig = t_next\n\n" + later, Unchanged);

        Assert.Equal("SC04", Assert.Single(problems).Rule);
    }

    /// <summary>A spawn line of the trigger, of a trigger two steps before it, or of the formation that takes the ship
    /// puts the anchor in space. So does a spawn line of a trigger that the trigger of the line does not start, because
    /// that trigger can run before the line. A system object and a label with a spawned member are in space too. A
    /// trigger that starts the trigger of the line counts also when the line starts it again on a loop. The game finds
    /// the anchor by its name, so a spawned solar with the name of the ship counts too.</summary>
    [Fact]
    public void SC04ASpawnBeforeTheLineOrAnObjectOfTheSystemGivesNoWarning()
    {
        const string chain = """
            [Trigger]
            nickname = t_a
            Cnd_True = no_params
            Act_SpawnShip = zz_pirate
            Act_ActTrig = t_b

            [Trigger]
            nickname = t_b
            Cnd_True = no_params
            Act_ActTrig = t2

            """;
        const string other = "[Trigger]\nnickname = t_other\nCnd_True = no_params\nAct_SpawnShip = zz_pirate\n\n";
        const string group = "[Trigger]\nnickname = t_g\nCnd_True = no_params\nAct_SpawnFormation = zz_form\nAct_ActTrig = t2\n\n";

        Assert.Empty(CheckLines(Play(", zz_escort"), Unchanged));
        Assert.Empty(CheckLines(chain + Play(", zz_pirate"), Unchanged));
        Assert.Empty(CheckLines(group + Play(", zz_pirate"), Unchanged));
        Assert.Empty(CheckLines(Play(", zz01_station"), Unchanged));
        Assert.Empty(CheckLines(Play(", zz_wing"), Unchanged));
        Assert.Empty(CheckLines(other + Play(", zz_pirate"), Unchanged));
        Assert.Empty(CheckLines(chain + Play(", zz_pirate") + "Act_ActTrig = t_a\n", Unchanged));
        const string solar = "[MsnSolar]\nnickname = zz_pirate\n\n[Trigger]\nnickname = t_s\nCnd_True = no_params\n" +
                             "Act_SpawnSolar = zz_pirate\n\n";
        Assert.Empty(CheckLines(solar + Play(", zz_pirate"), Unchanged));
    }

    /// <summary>
    /// A trigger that the trigger of the line starts, and that ends the camera after a wait shorter than the length of
    /// the cutscene times 1.15, gives the timer warning. A trigger that a trigger before the line starts counts too. A
    /// wait of at least the rounded-up value gives none. So does an end of the camera in the trigger of the line, and an
    /// end in a trigger further along, because its wait starts later.
    /// </summary>
    [Fact]
    public void G07AShortWaitOfTheTriggerThatEndsTheCameraGivesTheTimerWarning()
    {
        static string Revert(string nickname, string wait) =>
            $"[Trigger]\nnickname = {nickname}\nCnd_Timer = {wait}\nAct_RevertCam = no_params\n\n";
        var play = Play("") + "Act_ActTrig = t_back\n\n";

        var problem = Assert.Single(CheckLines(play + Revert("t_back", "5"), Unchanged));

        Assert.Equal(("G07", DiagnosticSeverity.Warning, "Act_CallThorn", 3),
            (problem.Rule, problem.Severity, problem.Key, problem.EntryIndex));
        Assert.Equal($"G07|t2|{FlybyLine}|t_back", problem.Subject);
        Assert.Equal("The camera of cutscene 'flyby' comes back 5 s after trigger 't2' starts, but the cutscene is 10 s " +
                     "long. The clock of a cutscene runs slower than real time, so the game can cut the end of the shot. " +
                     "Make the wait of 't_back' at least 12 s.", problem.Message);
        Assert.Single(CheckLines(play + Revert("t_back", "11.5"), Unchanged));
        Assert.Empty(CheckLines(play + Revert("t_back", "12"), Unchanged));
        Assert.Empty(CheckLines(play + Revert("t_back", "5")));

        const string parent = "[Trigger]\nnickname = t_p\nCnd_True = no_params\nAct_ActTrig = t2\nAct_ActTrig = t_back\n\n";
        Assert.Equal("G07", Assert.Single(CheckLines(parent + Play("") + "\n" + Revert("t_back", "5"), Unchanged)).Rule);

        var same = Play("") + "Act_RevertCam = no_params\nAct_ActTrig = t_back\n\n";
        Assert.Empty(CheckLines(same + Revert("t_back", "5"), Unchanged));
        const string middle = "[Trigger]\nnickname = t_mid\nCnd_True = no_params\nAct_ActTrig = t_back\n\n";
        Assert.Empty(CheckLines(Play("") + "Act_ActTrig = t_mid\n\n" + middle + Revert("t_back", "5"), Unchanged));
    }

    /// <summary>A trigger that ends the camera when a comm line ends always gives the line warning, because the editor
    /// does not know the length of the line.</summary>
    [Fact]
    public void G07AnEndOfTheCameraOnACommLineGivesTheLineWarning()
    {
        var text = Play("") + "Act_ActTrig = t_back\n\n" +
                   "[Trigger]\nnickname = t_back\nCnd_CommComplete = dx_zz_0010\nAct_RevertCam = no_params\n";

        var problem = Assert.Single(CheckLines(text, Unchanged with { Duration = 20 }));

        Assert.Equal(("G07", DiagnosticSeverity.Warning), (problem.Rule, problem.Severity));
        Assert.Equal("The camera of cutscene 'flyby' comes back when comm line 'dx_zz_0010' ends. The editor does not know " +
                     "the length of the line. If the line ends before 20 s, the game cuts the shot. To end the camera after " +
                     "the shot, make 't_back' wait 23 s.", problem.Message);
    }

    /// <summary>The wait of a trigger that ends the camera after the shot is the length of the script times 1.15,
    /// rounded up to whole seconds.</summary>
    [Fact]
    public void TheWaitAfterTheShotIsTheLengthTimesOnePointOneFiveRoundedUp() =>
        Assert.Equal([12d, 23d, 1d, 15d, 0d], new[] { 10f, 20f, 0.5f, 12.3f, 0f }.Select(SpaceCutsceneChecks.RevertWait));
}
