using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the schemas of the voices files and the sounds files: each retail section of both games has a schema,
/// and the fast checks (<c>EditSession.Check</c>) find no error in it. So the keys of the fork classes are all the keys
/// that the retail files use, and each retail value has the type of its key. No retail comm line has a <c>file</c>
/// line, because each retail voice has a bank.
/// </summary>
public sealed class VoiceSchemaRetailTests(ITestOutputHelper output)
{
    /// <summary>The warnings of the retail files, by section type and message, with their count. A sound of a room scene
    /// in <c>story_sounds.ini</c> has two <c>type</c> lines. HD Edition has no warning.</summary>
    private static readonly Dictionary<string, int> RetailWarnings = new(StringComparer.Ordinal)
    {
        ["[sound] 'type' has 2 lines. The game reads only the last line."] = 1,
    };

    [Fact]
    public void TheRetailVoicesAndSoundsFilesHaveNoError() =>
        Check(GameDataPaths.RequireBase(), "voiceschema", RetailWarnings);

    [Fact]
    public void TheVoicesAndSoundsFilesOfHdEditionHaveNoError() =>
        Check(GameDataPaths.RequireHde(), "voiceschemahde", new Dictionary<string, int>());

    private void Check(string baseFolder, string modId, Dictionary<string, int> knownWarnings)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var errors = new List<string>();
        var warnings = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var role in new[] { EditSession.VoicesRole, EditSession.SoundsRole })
        {
            var paths = session.DataFiles.Paths(role);
            // Both games read 18 voices files and 7 sounds files. So the proof cannot pass because it checks nothing.
            Assert.True(paths.Count >= 7, $"{role}: {paths.Count} files");
            foreach (var path in paths)
            {
                Assert.True(session.KnowsSchema(path), path);
                foreach (var target in session.Sections(path))
                {
                    var label = $"{role} [{target.Id.Type.ToLowerInvariant()}]";
                    counts[label] = counts.GetValueOrDefault(label) + 1;
                    if (session.Schema(target).Count == 0)
                        errors.Add($"{path}: {target.Id}: no schema");
                    foreach (var problem in session.Check(target))
                    {
                        if (problem.Severity == DiagnosticSeverity.Error)
                        {
                            errors.Add($"{path}: {problem.Message}");
                            continue;
                        }
                        var message = problem.Message[(problem.Message.IndexOf(": ", StringComparison.Ordinal) + 2)..];
                        var key = $"[{target.Id.Type.ToLowerInvariant()}] {message}";
                        warnings[key] = warnings.GetValueOrDefault(key) + 1;
                    }
                }
            }
        }

        foreach (var (label, count) in counts)
            output.WriteLine($"{label}: {count}");
        foreach (var error in errors.Take(50))
            output.WriteLine("error: " + error);
        foreach (var (label, count) in warnings)
            output.WriteLine($"warning ({count}): {label}");
        Assert.Empty(errors);
        Assert.Equal(knownWarnings, warnings);
        Assert.Equal(["sounds [sound]", "voices [mvoiceprop]", "voices [sound]", "voices [voice]"], counts.Keys);
        Assert.True(counts["voices [sound]"] > 20_000, $"{counts["voices [sound]"]} comm lines");
    }
}
