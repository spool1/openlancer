using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Export;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Publishing;
using OpenLancer.Data.Validation;
using OpenLancer.Runtime.Strings;
using OpenLancer.Runtime.Thn;
using OpenLancer.Tests;
using Xunit;

namespace OpenLancer.DataTests;

/// <summary>
/// The export of voices, sounds and base scenes for each retail game (sections G.2, G.3 and H.2 of the dialogue
/// design). An edit session makes a voice with two comm lines, a sound and a base scene with a new character, and
/// saves them. The base scene uses the room, the cutscene, the actor and the spot of a base scene of the game. The
/// merged target build, the drop-in zip and the FLMM script then hold each file and each <c>[Data]</c> line (see
/// <see cref="VoiceExportKit"/>). The packages go to a temporary folder. The tests only read the game data, and they
/// hold no retail text.
/// </summary>
public sealed class VoiceExportRetailTests(ITestOutputHelper output)
{
    static VoiceExportRetailTests() => AppHandler.ConsoleInit(silent: true);

    [Fact]
    public void AVoiceASoundAndABaseSceneExportForVanilla()
    {
        var root = GameDataPaths.RequireBase();

        Check(root, ExportTarget.Vanilla, "c9voice");

        RetailChecks.AssertBaseIsUnchanged(root);
    }

    /// <summary>The export also compares the build with the files of the retail game. The voice content adds lines and
    /// changes no line that HD Edition changed, so that check gives no warning.</summary>
    [Fact]
    public void AVoiceASoundAndABaseSceneExportForHdEdition()
    {
        var build = Check(GameDataPaths.RequireHde(), ExportTarget.HdEdition, "c9voicehde");

        Assert.Empty(TargetChecks.HdEditionLines(build, GameBase.Standard(GameDataPaths.RequireBase())));
    }

    /// <returns>The target build without placeholders.</returns>
    private TargetFiles Check(string root, ExportTarget target, string modId)
    {
        using var workspace = new RetailWorkspace(root, modId);
        var session = workspace.Open();
        var scene = Scene(session, $"{modId}_talk");
        output.WriteLine($"The base scene: {scene.Base}, {scene.Room}, {scene.Cutscene}, " +
                         $"{scene.Characters[0].Actor} at {scene.Characters[0].Spot}");
        var content = VoiceExportKit.Make(session, scene);
        var mod = Mod.Load(workspace.ModFolder);

        var build = Build(root, mod, keepPlaceholders: false);
        VoiceExportKit.AssertBuild(build, content);

        var package = DropInPackage.Write(build, mod.Manifest, target);
        foreach (var problem in package.Problems)
            output.WriteLine($"drop-in zip: {problem}");
        Assert.NotNull(package.Bytes);
        VoiceExportKit.AssertDropIn(package.Bytes, build, content, Path.Combine(workspace.Root, "install"));

        var placeholders = Build(root, mod, keepPlaceholders: true);
        var script = FlmmScript.Build(placeholders, mod, FlmmHeader.Of(PublishTexts.Of(mod.Manifest), target),
            probe: false);
        foreach (var problem in script.Problems)
            output.WriteLine($"FLMM package: {problem}");
        VoiceExportKit.AssertFlmm(script, placeholders, content);
        return build;
    }

    private static TargetFiles Build(string root, Mod mod, bool keepPlaceholders) =>
        TargetBuild.Run(GameBase.Standard(root), [mod], ModExport.DllName(mod.Id), DllStringResourceWriter.Instance,
            ThornEvaluator.Instance, keepPlaceholders);

    /// <summary>
    /// A base scene in the room of the first base scene of the game, in path order, that the plan takes. The new scene
    /// has the base, the room and the cutscene of that scene, and the actor of a character of it. The spot is the spot
    /// of that character, or else the first spot of the reserve. The new character has the costume of the NPC of the
    /// game character. The plan refusals go into the message of a failure.
    /// </summary>
    private static BaseSceneSpec Scene(EditSession session, string name)
    {
        var costumes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var npc in session.WorkingSections(session.Bases.SpecificNpcPath!)!.Where(s => Is(s.Name, "NPC")))
        {
            if (Value(npc, "nickname") is { } nickname && Value(npc, "base_appr") is { } costume)
                costumes.TryAdd(nickname, costume);
        }
        var scenes = session.Lists.List("base_scene")!.Entries.Select(e => e.Detail!)
            .Order(StringComparer.OrdinalIgnoreCase).ToList();
        var refusals = new List<string>();
        foreach (var path in scenes)
        {
            var sections = session.WorkingSections(path)!;
            var location = sections[0].LastOrDefault(e => Is(e.Name, "location"));
            if (location is not { Count: > 1 } || Value(sections[0], "action") is not { } action)
                continue;
            var reserve = sections.Where(s => Is(s.Name, "Reserve")).Select(s => Value(s, "spot"))
                .FirstOrDefault(s => s != null);
            foreach (var character in sections.Where(s => Is(s.Name, "Char")))
            {
                if (Value(character, "actor") is not { } actor || (Value(character, "spot") ?? reserve) is not { } spot ||
                    Value(character, "npc") is not { } npc || !costumes.TryGetValue(npc, out var costume))
                    continue;
                var spec = new BaseSceneSpec(name, location[0].ToString()!.Trim(), location[1].ToString()!.Trim(),
                    @"DATA\" + action)
                {
                    Characters = [new BaseSceneCharacter(actor) { Costume = costume, Spot = spot }],
                };
                var plan = BaseScenePlans.Create(session, spec);
                if (plan.CanRun)
                    return spec;
                refusals.AddRange(plan.Refusals.Select(r => $"{path}: {r.Message}"));
            }
        }
        throw new InvalidOperationException($"No base scene of {scenes.Count} has a character that a new scene can " +
                                            $"copy. {costumes.Count} NPCs have a costume. " +
                                            string.Join(" ", refusals.Take(3)));
    }

    private static string? Value(Section section, string key) =>
        section.LastOrDefault(e => Is(e.Name, key)) is { Count: > 0 } entry ? entry[0].ToString()!.Trim() : null;

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
