using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Studio.Commands;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// Retail proof of the schema and the lists of the nebula and asteroid field files (content phase C6, step 3). Each
/// volume file that a retail system file names gets its schema. The fast checks and the list checks find no error in
/// its sections. The proof lists the warnings with their count. The two retail nebula files with two [NebulaLight]
/// sections stay locked for a patch.
/// </summary>
public sealed class VolumeSchemaRetailTests(ITestOutputHelper output)
{
    /// <summary>The retail nebula files with two [NebulaLight] sections. A patch cannot find one of them.</summary>
    private static readonly string[] TwoLights =
    [
        @"DATA\SOLAR\NEBULA\Bw06_Kunashir_edge_nebula.ini", @"DATA\SOLAR\NEBULA\Hi01_Siniestre_edge_nebula.ini",
    ];

    /// <summary>The 208 volume files of the 259 [Nebula] and [Asteroids] sections of vanilla 1.1.</summary>
    [Fact]
    public void TheRetailVolumeFilesOfVanillaHaveNoFieldError() =>
        CheckAll(GameDataPaths.RequireBase(), "c6schema", (57, 151, 1539));

    /// <summary>HD Edition 0.7.1 names one field file less than vanilla, and its files have 4 sections more.</summary>
    [Fact]
    public void TheRetailVolumeFilesOfHdEditionHaveNoFieldError() =>
        CheckAll(GameDataPaths.RequireHde(), "c6schemahd", (57, 150, 1543));

    [Fact]
    public void TheTwoNebulaLightSectionsStayPatchLockedInVanilla() => AssertTwoLights(GameDataPaths.RequireBase(), "c6lights");

    [Fact]
    public void TheTwoNebulaLightSectionsStayPatchLockedInHdEdition() =>
        AssertTwoLights(GameDataPaths.RequireHde(), "c6lightshd");

    /// <summary>Runs the fast checks on each section of each volume file, and asserts that they give no error. The
    /// output lists the warnings by section type and message, with their count.</summary>
    /// <param name="expected">The numbers of the nebula files, of the field files and of their sections.</param>
    private void CheckAll(string baseFolder, string modId, (int Nebulae, int Fields, int Sections) expected)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        var nebulae = session.FieldFiles.Files("Nebula");
        var fields = session.FieldFiles.Files("Asteroids");
        var errors = new List<string>();
        var warnings = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var sections = 0;
        var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in nebulae.Concat(fields))
        {
            Assert.True(session.KnowsSchema(path), path);
            foreach (var target in session.Sections(path))
            {
                sections++;
                if (session.Schema(target).Count == 0)
                    unknown.Add(target.Id.Type);
                // The list checks of the new rules of the volume files: the shapes, the shape files, the walls, the
                // asteroids and the loot.
                foreach (var problem in session.Check(target).Concat(session.CheckLists(target)))
                {
                    if (problem.Severity == DiagnosticSeverity.Error)
                    {
                        errors.Add($"{path}: {problem.Message}");
                        continue;
                    }
                    var message = problem.Message[(problem.Message.IndexOf(": ", StringComparison.Ordinal) + 2)..];
                    var label = $"[{target.Id.Type.ToLowerInvariant()}] {message}";
                    warnings[label] = warnings.GetValueOrDefault(label) + 1;
                }
            }
        }

        output.WriteLine($"{nebulae.Count} nebula files, {fields.Count} field files, {sections} sections");
        output.WriteLine($"section types without a schema: {string.Join(", ", unknown)}");
        foreach (var error in errors)
            output.WriteLine("error: " + error);
        foreach (var (label, count) in warnings)
            output.WriteLine($"warning ({count}): {label}");
        Assert.Empty(errors);
        // The proof reads the sections of all volume files, so it cannot pass because it checks nothing. Each section
        // type of the retail files has a schema. Each hole of an [Exclusion Zones] section is checked on its own, so the
        // holes give no warning about repeated lines, and the retail files give no warning at all.
        Assert.Equal(expected, (nebulae.Count, fields.Count, sections));
        Assert.Empty(unknown);
        Assert.Empty(warnings);
        // Each file with [TexturePanels] has the shapes of its shape files, so the list checks of its shape keys ran.
        var withPanels = nebulae.Concat(fields).Where(p => session.Sections(p).Any(s => s.Id.Type.Equals("TexturePanels",
            StringComparison.OrdinalIgnoreCase))).ToList();
        output.WriteLine($"{withPanels.Count} files with [TexturePanels]");
        Assert.NotEmpty(withPanels);
        Assert.All(withPanels, p => Assert.NotEmpty(session.Lists.PanelsList("texture_shape", p)!.Entries));

        // Each [Shape] section of a shape file gives a shape, with the texture of the [Texture] before it as its detail.
        // No retail volume file names a shape file with [Shape] sections, so the proof reads the shapes of each shape
        // file on its own.
        var shapeSections = 0;
        foreach (var file in session.Lists.List("texture_panel_file")!.Entries.Select(e => @"DATA\" + e.Value))
        {
            var shapes = session.Lists.List("texture_shape", file)!;
            foreach (var shape in session.Sections(file).Where(s => s.Id.Type.Equals("Shape", StringComparison.OrdinalIgnoreCase)))
            {
                shapeSections++;
                var name = session.Get(shape)!.Lines("name")[^1].Values[0].ToString()!;
                Assert.True(shapes.Find(name) is { Detail.Length: > 0 }, $"{file}: [Shape] {name}");
            }
        }
        output.WriteLine($"{shapeSections} [Shape] sections in the shape files");
        Assert.True(shapeSections > 0);
    }

    private void AssertTwoLights(string baseFolder, string modId)
    {
        using var workspace = new RetailWorkspace(baseFolder, modId);
        var session = workspace.Open();
        foreach (var path in TwoLights)
        {
            Assert.True(session.KnowsSchema(path), path);
            var lights = session.Sections(path).Where(s => s.Id.Type.Equals("NebulaLight", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert.Equal(2, lights.Count);
            foreach (var light in lights)
            {
                var view = session.Get(light)!;
                var plan = FieldCommands.SetFields(session, light,
                    JsonNode.Parse("""{ "ambient": [1, 2, 3] }""")!.AsObject().ToList());
                output.WriteLine($"{light}: {view.ReadOnlyReason}");
                Assert.NotNull(view.PatchLock);
                Assert.False(plan.CanRun);
                Assert.Equal(view.ReadOnlyReason, plan.Refusals[0].Message);
            }
            // The other sections of the file take edits.
            Assert.Null(session.Get(session.Sections(path).First(s => s.Id.Type.Equals("Fog",
                StringComparison.OrdinalIgnoreCase)))!.ReadOnlyReason);
        }
    }
}
