using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The base scene checks of the save gate (see <see cref="BaseSceneChecks"/>): each problem of a base scene file that the
/// active mod adds or changes gives its reason. The same problem in the base game is a warning. The data is made up
/// (see <see cref="BaseSceneWorkspace"/>).
/// </summary>
public sealed class BaseSceneChecksTests
{
    private const string Path = BaseSceneWorkspace.ScenePath;

    /// <summary>The base scene checks of the base scene of the active mod with this text.</summary>
    private static List<Diagnostic> Check(string scene)
    {
        using var ws = BaseSceneWorkspace.Create(scene);
        return BaseSceneChecks.SaveProblems(ws.Session("act")).ToList();
    }

    private static Diagnostic Single(string scene, DiagnosticSeverity severity = DiagnosticSeverity.Error)
    {
        var problem = Assert.Single(Check(scene));
        Assert.Equal(severity, problem.Severity);
        return problem;
    }

    /// <summary>A base scene with a known room, a room cutscene, known characters and enough spots passes the save
    /// gate. Spots and actors compare without letter case.</summary>
    [Fact]
    public void AValidBaseSceneHasNoProblem()
    {
        using var ws = BaseSceneWorkspace.Create(BaseSceneWorkspace.Scene.Replace("Zs/NPC/Bar/02", "zs/npc/bar/02"));
        var session = ws.Session("act");

        Assert.Empty(BaseSceneChecks.SaveProblems(session));
        Assert.DoesNotContain(session.SaveProblems(), p => p.Severity == DiagnosticSeverity.Error);
        Assert.Empty(BaseSceneChecks.ProblemsOf(session, BaseSceneWorkspace.MissionPath));
    }

    [Fact]
    public void ABaseOrARoomThatTheGameDoesNotHaveStopsTheSave()
    {
        var room = Single(BaseSceneWorkspace.Scene.Replace("Ol01_01_Base, Bar", "Ol01_01_Base, Kitchen"));
        Assert.Equal($"The base scene {Path} plays in the room Kitchen of the base Ol01_01_Base, and the game has no such " +
                     "room. The scene never plays.", room.Message);
        Assert.Equal(("location", "CharacterEncounter"), (room.Key, room.Target!.Id.Type));

        var unknown = Single(BaseSceneWorkspace.Scene.Replace("Ol01_01_Base, Bar", "Ol09_01_Base, Bar"));
        Assert.Equal($"The base scene {Path} plays in the base Ol09_01_Base, and the game has no such base. The scene " +
                     "never plays.", unknown.Message);

        var none = Single(BaseSceneWorkspace.Scene.Replace("Location = Ol01_01_Base, Bar", "Location = Ol01_01_Base"));
        Assert.Equal($"The base scene {Path} has no Location line with a base and a room. The game does not play the " +
                     "scene.", none.Message);
        // The base and the room compare without letter case.
        Assert.Empty(Check(BaseSceneWorkspace.Scene.Replace("Ol01_01_Base, Bar", "ol01_01_base, BAR")));
    }

    [Fact]
    public void ACutsceneThatNoLayerHasOrASpaceCutsceneStopsTheSave()
    {
        var missing = Single(BaseSceneWorkspace.Scene.Replace(@"ol\ol_bar_talk.thn", @"ol\no_such.thn"));
        Assert.Equal($@"The base scene {Path} names the cutscene missions\ol\no_such.thn, and no mod and no game folder has " +
                     "it. The game cannot play the scene.", missing.Message);
        Assert.Equal("action", missing.Key);

        var space = Single(BaseSceneWorkspace.Scene.Replace(@"ol\ol_bar_talk.thn", @"ol\ol_space.thn"));
        Assert.Equal($@"The base scene {Path} names the space cutscene missions\ol\ol_space.thn. A base scene needs a " +
                     "room cutscene.", space.Message);
    }

    /// <summary>The game first finds a character of the room whose role is the actor: a fixture of the room in
    /// mBases.ini. Else it takes the character that <c>npc</c> names, else the character with the name of the actor.
    /// When it finds none, the retail games stop, so the save gate gives an error.</summary>
    [Fact]
    public void ACharacterThatTheGameCannotFindStopsTheSave()
    {
        const string end = " The game finds no character for the [Char], and the retail games stop when the scene starts. " +
                           "OpenLancer Play does not show it.";
        var npc = Single(BaseSceneWorkspace.Scene.Replace("npc = ol_trent", "npc = ol_nobody"));
        Assert.Equal($"The character ol_nobody of the base scene {Path} is not in specific_npc.ini. The actor trent is not " +
                     "such a character, and no character of the room Bar has it as its role." + end, npc.Message);
        Assert.Equal(("npc", "Char"), (npc.Key, npc.Target!.Id.Type));

        var actor = Single(BaseSceneWorkspace.Scene.Replace("npc = ol_trent\n", ""));
        Assert.Equal($"The actor trent of a [Char] of the base scene {Path} is not a character of specific_npc.ini. No " +
                     "character of the room Bar has the role trent either." + end, actor.Message);
        Assert.Equal("actor", actor.Key);

        var bare = Single(BaseSceneWorkspace.Scene.Replace("npc = ol_trent\nactor = trent", ""));
        Assert.Equal($"A [Char] of the base scene {Path} has no npc line and no actor." + end, bare.Message);

        var noActor = Single(BaseSceneWorkspace.Scene.Replace("npc = ol_trent\nactor = trent", "npc = ol_nobody"));
        Assert.Equal($"The character ol_nobody of the base scene {Path} is not in specific_npc.ini, and its [Char] has no " +
                     "actor." + end, noActor.Message);

        // An actor with the name of a character of specific_npc.ini gives the character. The cutscene has no entity
        // with that actor, so only that warning remains.
        var named = Single(BaseSceneWorkspace.Scene.Replace("npc = ol_trent", "npc = ol_nobody")
            .Replace("actor = trent", "actor = ol_trent"), DiagnosticSeverity.Warning);
        Assert.StartsWith(@"The cutscene missions\ol\ol_bar_talk.thn has no character entity with the actor ol_trent.",
            named.Message);

        // The bar has a fixture with the role bartender, so the game finds that character, also when the npc line names
        // no character. Only the warning about the actor remains.
        foreach (var role in new[] { "actor = BARTENDER", "npc = ol_nobody\nactor = bartender" })
        {
            var fixture = Single(BaseSceneWorkspace.Scene.Replace("npc = ol_trent\nactor = trent", role),
                DiagnosticSeverity.Warning);
            Assert.StartsWith(@"The cutscene missions\ol\ol_bar_talk.thn has no character entity with the actor ",
                fixture.Message);
        }

        // Without a known room, the check cannot tell the roles, so only the error of the room remains.
        var room = Single(BaseSceneWorkspace.Scene.Replace("Ol01_01_Base, Bar", "Ol01_01_Base, Kitchen")
            .Replace("npc = ol_trent\n", ""));
        Assert.Equal("location", room.Key);
    }

    /// <summary>A character whose actor no character entity of the cutscene has gets a warning. A COMPOUND with an
    /// actor is no character entity. A character without an actor gets a warning too.</summary>
    [Fact]
    public void AnActorThatTheCutsceneDoesNotHaveGivesAWarning()
    {
        var actor = Single(BaseSceneWorkspace.Scene.Replace("actor = trent", "actor = extra"), DiagnosticSeverity.Warning);
        Assert.Equal(@"The cutscene missions\ol\ol_bar_talk.thn has no character entity with the actor extra. The " +
                     "character ol_trent stands at its spot and does not act in the scene.", actor.Message);
        Assert.Equal("actor", actor.Key);

        var none = Single(BaseSceneWorkspace.Scene.Replace("\nactor = trent", ""), DiagnosticSeverity.Warning);
        Assert.Equal($"The character ol_trent of the base scene {Path} has no actor. No cutscene can move it, and " +
                     "OpenLancer Play does not show it.", none.Message);
    }

    [Fact]
    public void AValueAboveItsRetailLengthStopsTheSave()
    {
        var script = "missions\\ol\\" + new string('s', 52) + ".thn";
        Assert.Contains(Check(BaseSceneWorkspace.Scene.Replace(@"missions\ol\ol_bar_talk.thn", script)),
            p => p.Message == $"The base scene {Path} names the cutscene {script} with 68 characters. The retail games " +
                 "read at most 63 characters of this path, so the scene never plays. Give the cutscene a shorter name.");

        var longBase = "Ol01_01_Base_" + new string('b', 19);
        Assert.Contains(Check(BaseSceneWorkspace.Scene.Replace("Ol01_01_Base,", longBase + ",")),
            p => p.Message == $"The base scene {Path} names the base {longBase} with 32 characters. The retail games read " +
                 "at most 31 characters of the base, so the scene never plays. Use a base with a shorter nickname.");

        var room = new string('r', 64);
        Assert.Contains(Check(BaseSceneWorkspace.Scene.Replace(", Bar", ", " + room)),
            p => p.Message.StartsWith($"The base scene {Path} names the room {room} with 64 characters. The retail games " +
                                      "read at most 63 characters of the room"));

        var actor = new string('a', 32);
        var problem = Assert.Single(Check(BaseSceneWorkspace.Scene.Replace("actor = trent", "actor = " + actor)),
            p => p.Severity == DiagnosticSeverity.Error);
        Assert.Equal($"The base scene {Path} names the actor {actor} with 32 characters. The retail games read at most 31 " +
                     "characters of the actor, so no cutscene can move the character.", problem.Message);
        Assert.Equal("actor", problem.Key);
    }

    [Fact]
    public void ASpotThatTheRoomDoesNotHaveStopsTheSave()
    {
        var reserve = Single(BaseSceneWorkspace.Scene.Replace("spot = Zs/NPC/Bar/02/A/Stand",
            "spot = Zs/NPC/Bar/09/A/Stand\nspot = Zs/NPC/Bar/02/A/Stand"));
        Assert.Equal("The room Bar of the base Ol01_01_Base has no spot Zs/NPC/Bar/09/A/Stand. The game drops the spot. " +
                     $"The spots of the room are: {string.Join(", ", BaseSceneWorkspace.BarSpots)}.", reserve.Message);
        Assert.Equal(("spot", "Reserve", 0), (reserve.Key, reserve.Target!.Id.Type, reserve.EntryIndex));

        // The camera of the set script has no zs or zg name, so the retail games make no character place from it.
        var camera = Single(BaseSceneWorkspace.Scene.Replace("spot = Zs/NPC/Bar/02/A/Stand",
            "spot = Camera_0\nspot = Zs/NPC/Bar/02/A/Stand"));
        Assert.StartsWith("The room Bar of the base Ol01_01_Base has no spot Camera_0. The game drops the spot.",
            camera.Message);

        // The character with an unknown spot takes the spot of the reserve. So the other character has no spot.
        var problems = Check(BaseSceneWorkspace.Scene.Replace("spot = Zs/NPC/Bar/01/A/Stand", "spot = Zs/NPC/Bar/09/A/Stand"));
        Assert.Equal(2, problems.Count);
        Assert.Equal("The room Bar of the base Ol01_01_Base has no spot Zs/NPC/Bar/09/A/Stand. The game reads it as no spot, " +
                     "so the character takes the next free spot of the reserve. The spots of the room are: " +
                     $"{string.Join(", ", BaseSceneWorkspace.BarSpots)}.", problems[0].Message);
        Assert.Equal(("spot", "Char"), (problems[0].Key, problems[0].Target!.Id.Type));
        Assert.Equal($"The base scene {Path} has 2 characters without a spot and only 1 spot in its reserve. OpenLancer Play " +
                     "does not put a character without a free spot in the room. Add a spot for each character.",
            problems[1].Message);
        Assert.Equal(DiagnosticSeverity.Warning, problems[1].Severity);
    }

    /// <summary>Many retail base scenes have a character without a spot. OpenLancer Play does not put such a character in
    /// the room, so the check gives a warning.</summary>
    [Fact]
    public void TooFewSpotsInTheReserveGiveAWarning()
    {
        using var ws = BaseSceneWorkspace.Create(BaseSceneWorkspace.Scene.Replace("[Reserve]\nspot = Zs/NPC/Bar/02/A/Stand\n", ""));
        var session = ws.Session("act");

        var problem = Assert.Single(BaseSceneChecks.SaveProblems(session));

        Assert.Equal($"The base scene {Path} has 1 character without a spot and only 0 spots in its reserve. OpenLancer Play " +
                     "does not put a character without a free spot in the room. Add a spot for each character.",
            problem.Message);
        Assert.Equal((DiagnosticSeverity.Warning, "spot", "Char"), (problem.Severity, problem.Key, problem.Target!.Id.Type));
        Assert.Equal("ol_trent", BaseTemplate.Last(session.WorkingSection(problem.Target)!, "npc"));
    }

    /// <summary>
    /// The base game has a base scene with a reserve spot that the bar does not have. The save gate does not read it,
    /// because the active mod does not change it. The problems of the file give the problem as a warning of the base
    /// game. When the active mod replaces the file with its own copy, the lines come from the mod, so the problem stops
    /// the save.
    /// </summary>
    [Fact]
    public void AProblemOfTheBaseGameIsAWarning()
    {
        using (var ws = BaseSceneWorkspace.Create(scene: null))
        {
            var session = ws.Session("act");

            Assert.Empty(BaseSceneChecks.SaveProblems(session));
            var warning = Assert.Single(BaseSceneChecks.ProblemsOf(session, BaseSceneWorkspace.BaseScenePath));
            Assert.Equal((DiagnosticSeverity.Warning, MessageOrigin.BaseGame), (warning.Severity, warning.Origin));
            Assert.Equal("The room Bar of the base Ol01_01_Base has no spot Zs/NPC/Bar/09/A/Stand. The game drops the spot. " +
                         $"The spots of the room are: {string.Join(", ", BaseSceneWorkspace.BarSpots)}. " +
                         EditSession.BaseGameSaveSuffix, warning.Message);
            var error = Assert.Single(BaseSceneChecks.AllErrors(session));
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        }

        using (var ws = BaseSceneWorkspace.Create(scene: null))
        {
            var copy = System.IO.Path.Combine(ws.ModFolder("act"), "files", BaseSceneWorkspace.BaseScenePath);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy)!);
            System.IO.File.WriteAllText(copy, """
                [CharacterEncounter]
                Location = Ol01_01_Base, Bar
                action = missions\ol\ol_bar_talk.thn
                [Reserve]
                spot = Zs/NPC/Bar/09/A/Stand
                spot = Zs/NPC/Bar/03/A/Sit
                """);
            var session = ws.Session("act");

            var error = Assert.Single(BaseSceneChecks.SaveProblems(session));
            Assert.Equal((DiagnosticSeverity.Error, "spot"), (error.Severity, error.Key));
            Assert.Contains(session.SaveProblems(), p => p.Message == error.Message);
        }
    }

    /// <summary>
    /// The active mod replaces specific_npc.ini without the character of a base scene of the base game. The problem of
    /// that character reads the file of the mod, so the problems of the base scene give an error, not a warning of the
    /// base game. The other problem of the file stays a warning of the base game.
    /// </summary>
    [Fact]
    public void AChangedFileThatAProblemReadsMakesItAnErrorOfTheMod()
    {
        using var ws = BaseSceneWorkspace.Create(scene: null);
        var copy = System.IO.Path.Combine(ws.ModFolder("act"), "files", BaseSceneWorkspace.SpecificNpcPath);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy)!);
        System.IO.File.WriteAllText(copy, "[NPC]\nnickname = ol_trent\nbase_appr = ol_costume\nindividual_name = 2\n");
        var session = ws.Session("act");

        var problems = BaseSceneChecks.ProblemsOf(session, BaseSceneWorkspace.BaseScenePath);

        Assert.Equal(2, problems.Count);
        Assert.Equal((DiagnosticSeverity.Warning, MessageOrigin.BaseGame, "spot"),
            (problems[0].Severity, problems[0].Origin, problems[0].Key));
        Assert.Equal((DiagnosticSeverity.Error, "npc"), (problems[1].Severity, problems[1].Key));
        Assert.StartsWith($"The character ol_juni of the base scene {BaseSceneWorkspace.BaseScenePath} is not in " +
                          "specific_npc.ini.", problems[1].Message, System.StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A room whose set script the session cannot read has no known spots, so the spot check does not
    /// run.</summary>
    [Fact]
    public void ARoomWithoutASetScriptChecksNoSpot()
    {
        using var ws = BaseSceneWorkspace.Create(BaseSceneWorkspace.Scene.Replace("Zs/NPC/Bar/02", "Zs/NPC/Bar/09"));
        ws.WriteBase(BaseWorkspace.BarPath, "[Room_Info]\n");
        var session = ws.Session("act");

        Assert.Empty(BaseSceneChecks.SaveProblems(session));
    }
}
