using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the base scene files of both games. Each file of the list of the base scenes is a base scene file
/// with a schema, and the fast checks find no error in it or in <c>specific_npc.ini</c>. Each spot of each file resolves
/// in its room, or the test lists it: the retail games drop a spot that the room does not have. The base scene checks
/// give no error on the retail data. The test counts their warnings by kind.
/// </summary>
public sealed class BaseSceneRetailTests(ITestOutputHelper output)
{
    // The cutscenes of HD Edition are text, and the native compiler loads from the x64 folder of the test output.
    static BaseSceneRetailTests() => AppHandler.ConsoleInit(silent: true);

    /// <summary>
    /// The warnings of the base scene checks on the data of both games, by kind. In 48 files a character has no spot
    /// and the reserve has no free spot for it. OpenLancer Play does not put such a character in the room. In 6 files
    /// the cutscene does not bind the actor of a character. Each is a warning of the base game.
    /// </summary>
    private static Dictionary<string, int> RetailWarnings() => new(StringComparer.Ordinal)
    {
        ["actor not in the cutscene"] = 6,
        ["too few spots in the reserve"] = 48,
    };

    [Fact]
    public void TheRetailBaseScenesHaveNoError() => Check(GameDataPaths.RequireBase(), "basescene", RetailWarnings());

    [Fact]
    public void TheBaseScenesOfHdEditionHaveNoError() => Check(GameDataPaths.RequireHde(), "basescenehde", RetailWarnings());

    private void Check(string baseFolder, string modId, Dictionary<string, int> knownWarnings)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var scenes = session.Lists.List("base_scene")!.Entries.Select(e => e.Detail!).ToList();
        var npcPath = session.Bases.SpecificNpcPath!;
        var errors = new List<string>();
        var fieldWarnings = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in scenes.Append(npcPath))
        {
            Assert.True(path == npcPath || session.IsBaseSceneFile(path), path);
            Assert.True(session.KnowsSchema(path), path);
            foreach (var target in session.Sections(path))
            {
                if (session.Schema(target).Count == 0)
                    errors.Add($"{path}: {target.Id}: no schema");
                foreach (var problem in session.Check(target))
                {
                    if (problem.Severity == DiagnosticSeverity.Error)
                        errors.Add($"{path}: {problem.Message}");
                    else
                    {
                        var key = $"[{target.Id.Type.ToLowerInvariant()}] " +
                                  problem.Message[(problem.Message.IndexOf(": ", StringComparison.Ordinal) + 2)..];
                        fieldWarnings[key] = fieldWarnings.GetValueOrDefault(key) + 1;
                    }
                }
            }
        }

        var (spots, unresolved) = Spots(session, scenes);
        var checkErrors = BaseSceneChecks.AllErrors(session);
        var checkWarnings = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var problem in scenes.SelectMany(p => BaseSceneChecks.ProblemsOf(session, p)))
        {
            // The rule of the base game makes each problem of a file that no mod changes a warning of the base game.
            Assert.Equal((DiagnosticSeverity.Warning, MessageOrigin.BaseGame), (problem.Severity, problem.Origin));
            var kind = Kind(problem.Message);
            checkWarnings[kind] = checkWarnings.GetValueOrDefault(kind) + 1;
        }

        output.WriteLine($"base scene files: {scenes.Count}, spots: {spots}, spots that do not resolve: {unresolved.Count}");
        foreach (var line in unresolved)
            output.WriteLine("spot that does not resolve: " + line);
        foreach (var error in errors.Concat(checkErrors.Select(e => $"{e.Target}: {e.Message}")).Take(50))
            output.WriteLine("error: " + error);
        foreach (var (label, count) in fieldWarnings)
            output.WriteLine($"field warning ({count}): {label}");
        foreach (var (kind, count) in checkWarnings)
            output.WriteLine($"check warning ({count}): {kind}");
        // Both games have 68 base scene files with 68 spots, so the proof cannot pass because it checks nothing.
        Assert.True(scenes.Count > 50, $"{scenes.Count} base scene files");
        Assert.True(spots > 50, $"{spots} spots");
        Assert.Empty(errors);
        Assert.Empty(fieldWarnings);
        Assert.Empty(unresolved);
        Assert.Empty(checkErrors);
        Assert.Equal(knownWarnings, checkWarnings);
    }

    /// <summary>The number of the spot lines of the base scene files, and each spot that does not resolve in the room of
    /// its file. The test reads the rooms and the spots itself, with the room map and the set scripts of the
    /// session.</summary>
    private static (int Spots, List<string> Unresolved) Spots(EditSession session, IReadOnlyList<string> scenes)
    {
        var count = 0;
        var unresolved = new List<string>();
        foreach (var path in scenes)
        {
            var sections = session.WorkingSections(path)!;
            var location = sections[0].LastOrDefault(e => e.Name.Equals("location", StringComparison.OrdinalIgnoreCase));
            var baseName = location is { Count: > 0 } ? location[0].ToString()!.Trim() : null;
            var room = location is { Count: > 1 } ? location[1].ToString()!.Trim() : null;
            var file = baseName == null || room == null
                ? null
                : session.Bases.RoomsOf(baseName).FirstOrDefault(r => r.Nickname.Equals(room, StringComparison.OrdinalIgnoreCase));
            var known = file == null ? null : RoomSpots.Of(session, RoomSpots.SetScriptOf(session, file.File));
            foreach (var section in sections.Where(s => s.Name is "Reserve" or "Char"))
            {
                foreach (var entry in section.Where(e => e.Name.Equals("spot", StringComparison.OrdinalIgnoreCase)))
                {
                    count++;
                    var spot = entry[0].ToString()!.Trim();
                    if (known == null || !known.Contains(spot, StringComparer.OrdinalIgnoreCase))
                        unresolved.Add($"{path} [{section.Name}] {spot} in {baseName}, {room}");
                }
            }
        }
        return (count, unresolved);
    }

    /// <summary>The kind of a message of the base scene checks: the message without the names of the file, the
    /// characters and the cutscenes.</summary>
    private static string Kind(string message) =>
        message.Contains("without a spot and only", StringComparison.Ordinal) ? "too few spots in the reserve"
        : message.Contains("has no character entity with the actor", StringComparison.Ordinal) ? "actor not in the cutscene"
        : message.Contains("has no actor", StringComparison.Ordinal) ? "character without an actor"
        : message;
}
