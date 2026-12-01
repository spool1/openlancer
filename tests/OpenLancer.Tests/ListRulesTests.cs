using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data.Schema.Audio;
using LibreLancer.Data.Schema.Characters;
using LibreLancer.Data.Schema.Effects;
using LibreLancer.Data.Schema.Equipment;
using LibreLancer.Data.Schema.Fuses;
using LibreLancer.Data.Schema.Goods;
using LibreLancer.Data.Schema.InitialWorld;
using LibreLancer.Data.Schema.Pilots;
using LibreLancer.Data.Schema.Ships;
using LibreLancer.Data.Schema.Solar;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Ini;
using Xunit;

namespace OpenLancer.Tests;

/// <summary>
/// The rule data of the data lists (section 20.1 item 1 of the M21 design). A renamed key or class of an upstream merge
/// breaks a rule here, in the build, and not in the hands of a user.
/// </summary>
public sealed class ListRulesTests
{
    /// <summary>The <c>[ParsedIni]</c> class of each role whose files the generated parsers read.</summary>
    private static readonly Dictionary<string, Type> Parsed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["solar"] = typeof(SolararchIni),
        ["stars"] = typeof(StararchIni),
        ["loadouts"] = typeof(LoadoutsIni),
        ["groups"] = typeof(InitialWorldIni),
        ["pilots"] = typeof(PilotsIni),
        ["sounds"] = typeof(AudioIni),
        ["effects"] = typeof(EffectsIni),
        ["explosions"] = typeof(ExplosionsIni),
        ["fuses"] = typeof(FuseIni),
        ["equipment"] = typeof(EquipmentIni),
        ["ships"] = typeof(ShiparchIni),
        ["goods"] = typeof(GoodsIni),
        ["markets"] = typeof(MarketsIni),
        ["costumes"] = typeof(CostumesIni),
        ["system"] = typeof(StarSystem),
        // The room files of the bases (decision D135 of the M8b design).
        ["room"] = typeof(Room),
        // The base files, and the bar and mission data of the bases (section C.3 of the bases design).
        ["base_files"] = typeof(Base),
        ["mbases"] = typeof(LibreLancer.Data.Schema.MBases.MBasesIni),
        // The nebula and asteroid field files that the system files name (milestone M3).
        ["nebula_files"] = typeof(Nebula),
        ["field_files"] = typeof(AsteroidField),
        // The mission scripts, the NPC ship builds and the formation shapes (section 14.1 of the M6a design).
        ["mission"] = typeof(LibreLancer.Data.Schema.Missions.MissionIni),
        ["mission_ships"] = typeof(LibreLancer.Data.Schema.Missions.NPCShipIni),
        ["specific_npc"] = typeof(LibreLancer.Data.Schema.Missions.SpecificNPCIni),
        ["formations"] = typeof(LibreLancer.Data.Schema.Missions.FormationsIni),
    };

    /// <summary>The section classes of the files that the engine reads itself and gives section by section to a
    /// generated parser.</summary>
    private static readonly Dictionary<(string Role, string Section), Type> Classes = new()
    {
        [("universe", "system")] = typeof(LibreLancer.Data.Schema.Universe.StarSystem),
        [("universe", "base")] = typeof(Base),
        [("bodyparts", "head")] = typeof(Bodypart),
        [("bodyparts", "body")] = typeof(Bodypart),
        [("bodyparts", "lefthand")] = typeof(Bodypart),
        [("bodyparts", "righthand")] = typeof(Bodypart),
        [("bodyparts", "accessory")] = typeof(Accessory),
        // The asteroid archetypes of the Assets panel (milestone M23, AsteroidArchIni.cs), and the mines of the cutscene
        // templates (section 12.1 of the M8b design).
        [("asteroids", "asteroid")] = typeof(Asteroid),
        [("asteroids", "asteroidmine")] = typeof(Asteroid),
        // The moving asteroids of the fields (AsteroidArchIni.cs:36-41).
        [("asteroids", "dynamicasteroid")] = typeof(LibreLancer.Data.Schema.Solar.DynamicAsteroid),
    };

    /// <summary>The keys of the [Texture] sections of a shape file, which the engine reads by hand
    /// (TexturePanels.cs:73-137).</summary>
    private static readonly string[] TextureKeys = ["file", "texture_name", "shape_name", "dim", "tex_shape", "name"];

    /// <summary>The keys that a hand parser reads, for the files without a section class (VoicesIni.cs:32-44,
    /// GraphIni.cs:24-63).</summary>
    private static readonly Dictionary<(string Role, string Section), string[]> HandKeys = new()
    {
        [("voices", "voice")] = ["nickname", "extend"],
        [("igraph", "igraph")] = ["nickname", "type", "point"],
    };

    private static readonly ListRules Rules = ListRules.Retail;

    /// <summary>The schema of a section type of a role, or null when the role has none (a data-only role).</summary>
    private static SectionSchema? Schema(string role, string section)
    {
        if (Parsed.TryGetValue(role, out var ini))
            return SchemaCatalog.Section(ini, section);
        return Classes.TryGetValue((role, section.ToLowerInvariant()), out var type)
            ? SchemaCatalog.SectionClass(type, section)
            : null;
    }

    private static bool Knows(string role, string section, string key) =>
        Schema(role, section)?.Key(key) != null ||
        HandKeys.TryGetValue((role, section.ToLowerInvariant()), out var keys) &&
        keys.Contains(key, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void TheResourceParses()
    {
        Assert.NotEmpty(Rules.Roles);
        Assert.NotEmpty(Rules.Lists);
        Assert.NotEmpty(Rules.All);
        Assert.Throws<InvalidDataException>(() => ListRules.Parse("{ \"roles\": {} }"));
    }

    [Fact]
    public void EachRuleNamesASectionTypeAndAKeyOfTheSchemaOfItsRole()
    {
        foreach (var rule in Rules.All)
        {
            var name = $"{rule.Role} [{rule.Section}] {rule.Key}";
            Assert.True(Rules.Roles.ContainsKey(rule.Role), name);
            var schema = Schema(rule.Role, rule.Section);
            Assert.True(schema != null, $"{name}: the schema of the role has no section type [{rule.Section}].");
            var key = schema.Key(rule.Key);
            Assert.True(key != null, $"{name}: the schema has no key '{rule.Key}'.");
            // The line type of the key is a string, a string array, or an entry handler.
            Assert.True(key.ClrType == null || key.ClrType == typeof(string) || key.ClrType == typeof(string[]),
                $"{name}: the key reads {key.ClrType}.");
        }
    }

    [Fact]
    public void EachListSourceNamesSectionTypesAndKeysOfItsRole()
    {
        foreach (var list in Rules.Lists.Values)
        {
            if (list.Enum != null)
            {
                Assert.True(typeof(LibreLancer.Data.FLHash).Assembly.GetType(list.Enum) is { IsEnum: true }, list.Id);
                continue;
            }
            var source = list.Source!;
            // A files list has no sections: its entries are the paths of files (section 5.6 of the M8b design). The
            // cutscenes are .thn files of any folder. The nebula and asteroid files are the INI files of one folder
            // whose sections are all sections of one [ParsedIni] class (milestone M22). The models are the model files
            // below the data folder (milestone M23).
            // The clips are the scripts of the animation files that the [Animations] lines of bodyparts.ini name
            // (section 12.1 of the M8b design, BodypartsIni.cs:30-36).
            if (source.AnimationScripts)
            {
                Assert.Equal(("bodyparts", 0), (source.Role, source.Sections.Count));
                continue;
            }
            if (source.Files != null)
            {
                // The shape files are the INI files with [Texture] sections (milestone C6). The hole walls are the
                // models of the nebula folder.
                Assert.True(source.Files switch
                {
                    [".thn"] => source.Folder == null && source.FileClass == null,
                    [".ini"] => source.Folder != null && (source.FileClassType != null || source.FileSections != null),
                    [".cmp", ".3db", ".sph"] => source.Folder == "." && source.FileClass == null,
                    [".3db", ".cmp"] => source.Folder != null && source.FileClass == null,
                    _ => false,
                }, list.Id);
                continue;
            }
            // The shapes come from the [Texture] and [Shape] sections of the shape files of the scope panels (milestone
            // C6).
            if (source.Panels)
            {
                Assert.Equal((null, "Texture"), (source.Role, source.Values?.Section));
                Assert.Equal(["Shape"], source.Sections);
                Assert.All(source.Values!.Value.Keys.Concat(source.Keys!).Concat(list.Detail),
                    k => Assert.Contains(k, TextureKeys));
                continue;
            }

            var role = source.Scoped ? source.Role ?? "system" : source.Role!;
            Assert.True(Rules.Roles.ContainsKey(role), list.Id);
            if (!Rules.Roles[role].Engine)
                continue;
            foreach (var section in source.Sections)
            {
                var keys = (source.Keys ?? [SectionKeys.For(section).KeyEntry!]).Concat(source.Where.Keys)
                    .Concat(list.Requires).Concat(list.Detail);
                foreach (var key in keys)
                    Assert.True(Knows(role, section, key), $"{list.Id}: [{section}] {key} in role {role}");
            }
        }
    }

    [Fact]
    public void EachRuleNamesKnownListsAndNoTwoRulesShareAnAddress()
    {
        foreach (var rule in Rules.All)
        {
            Assert.NotEmpty(rule.Lists);
            Assert.All(rule.Lists, l => Assert.True(Rules.Lists.ContainsKey(l), $"{rule.Key}: list {l}"));
        }
        var addresses = Rules.All.GroupBy(r => (r.Role.ToLowerInvariant(), r.Section.ToLowerInvariant(),
            r.Key.ToLowerInvariant(), r.Index)).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(addresses);
    }

    /// <summary>Decisions D109 and D82: a closed rule needs an engine line and a list whose files the engine reads. A
    /// required rule needs an engine line and the effect drop, crash or loadBreak. A room without set_script crashes the
    /// game (review finding R3 of the M8b design).</summary>
    [Fact]
    public void ClosedAndRequiredRulesHaveEvidence()
    {
        foreach (var rule in Rules.All)
        {
            var name = $"{rule.Role} [{rule.Section}] {rule.Key} ({rule.Index})";
            if (rule.Closed)
            {
                Assert.False(string.IsNullOrWhiteSpace(rule.Evidence), name);
                Assert.False(rule.Evidence!.StartsWith("Open", StringComparison.Ordinal), name);
                foreach (var list in rule.Lists.Select(l => Rules.Lists[l]))
                {
                    var role = list.Source is { Scoped: false, Role: { } r } ? r : null;
                    Assert.True(role == null || Rules.Roles[role].Engine, $"{name}: list {list.Id} is data only.");
                }
            }
            else
                Assert.Equal(RuleEffect.None, rule.Effect);
            if (rule.Required || rule.RequiredWith != null)
            {
                Assert.False(string.IsNullOrWhiteSpace(rule.Evidence), name);
                Assert.Contains(rule.Effect, new[] { RuleEffect.Drop, RuleEffect.Crash, RuleEffect.LoadBreak });
            }
            // A crash rule tells when the game crashes, for example when the player docks.
            if (rule.Effect == RuleEffect.Crash)
                Assert.False(string.IsNullOrWhiteSpace(rule.Consequence), name);
        }
    }

    /// <summary>Each error tells what the game does with the data, in plain words (decision D82, as decided on
    /// 2026-10-18).</summary>
    [Fact]
    public void EachClosedRuleTellsWhatTheGameDoes()
    {
        foreach (var rule in Rules.All.Where(r => r.Closed))
        {
            var name = $"{rule.Role} [{rule.Section}] {rule.Key} ({rule.Index})";
            Assert.False(rule.ConsequenceText.Contains("engine", StringComparison.OrdinalIgnoreCase), name);
            Assert.EndsWith(".", rule.ConsequenceText);
            Assert.EndsWith(".", rule.MissingText);
        }
        var curve = Assert.Single(Rules.Rules("system", "LightSource", "atten_curve"));
        Assert.Equal("The game stops loading with this value.", curve.ConsequenceText);
        var explosion = Assert.Single(Rules.Rules("equipment", "Munition", "explosion_arch"));
        Assert.Equal("The game stops loading without this key.", explosion.MissingText);
        var dock = Assert.Single(Rules.Rules("system", "Object", "dock_with"));
        Assert.Equal((RuleEffect.Crash, "The game crashes when the player docks here."), (dock.Effect, dock.ConsequenceText));
        Assert.Equal("The game drops this object.", Assert.Single(Rules.Rules("system", "Object", "archetype")).ConsequenceText);
    }

    /// <summary>A minimal rule data with one files list, for the parse tests of the M22 fields.</summary>
    private static string FilesRules(string listSource, string ruleFlags) => $$"""
        {
          "roles": { "system": { "systemFiles": true } },
          "lists": [
            { "id": "zone_of_system", "label": "Zone", "kind": "Zone", "source": { "scope": "file", "sections": ["zone"] } },
            { "id": "nebula_file", "label": "Nebula file", "kind": "Nebula", "source": {{listSource}} }
          ],
          "rules": [
            { "role": "system", "section": "Nebula", "key": "file", "list": "nebula_file", "closed": true,
              "effect": "loadBreak", "evidence": "Schema\\Universe\\Nebula.cs:38-45"{{ruleFlags}} }
          ]
        }
        """;

    /// <summary>The flag exists accepts a file outside the list, so it needs a list of files (decision D160 of the M22
    /// design).</summary>
    [Fact]
    public void ExistsNeedsAFilesList()
    {
        var files = ListRules.Parse(FilesRules("""{ "files": ".ini", "folder": "SOLAR\\NEBULA" }""", """, "exists": true"""));
        Assert.True(Assert.Single(files.Rules("system", "Nebula", "file")).Exists);

        var error = Assert.Throws<InvalidDataException>(() => ListRules.Parse(
            FilesRules("""{ "files": ".ini" }""", """, "exists": true""").Replace("\"list\": \"nebula_file\"",
                "\"list\": \"zone_of_system\"", StringComparison.Ordinal)));
        Assert.Contains("needs a files list", error.Message);
        Assert.False(Assert.Single(ListRules.Parse(FilesRules("""{ "files": ".ini" }""", "")).All).Exists);
    }

    /// <summary>Decision D293 of the M23 design: the <c>files</c> key of a list source takes one extension or a list of
    /// extensions, each with its dot.</summary>
    [Fact]
    public void FilesTakeOneExtensionOrAList()
    {
        Assert.Equal([".ini"], ListRules.Parse(FilesRules("""{ "files": ".ini" }""", "")).Lists["nebula_file"].Source!.Files!);
        Assert.Equal([".cmp", ".3db"],
            ListRules.Parse(FilesRules("""{ "files": [".cmp", ".3db"] }""", "")).Lists["nebula_file"].Source!.Files!);
        Assert.Throws<InvalidDataException>(() => ListRules.Parse(FilesRules("""{ "files": [] }""", "")));
        Assert.Throws<InvalidDataException>(() => ListRules.Parse(FilesRules("""{ "files": ["cmp"] }""", "")));

        // The retail lists of the asset browser: the asteroid archetypes and the models below the data folder.
        Assert.Equal("asteroids", Rules.Lists["asteroid"].Source!.Role);
        Assert.Equal(["Asteroid"], Rules.Lists["asteroid"].Source!.Sections);
        Assert.Equal("asteroids", Rules.Roles["asteroids"].Data);
        Assert.Equal([".cmp", ".3db", ".sph"], Rules.Lists["model"].Source!.Files!);
        Assert.Equal(".", Rules.Lists["model"].Source!.Folder);
    }

    /// <summary>The sourceKind animationScripts gives the clips of the animation files of a role (section 12.1 of the
    /// M8b design). It needs a role and no sections, values, files or scope. Another source kind is an error.</summary>
    [Fact]
    public void TheAnimationSourceKindNeedsARoleAndNoSections()
    {
        Assert.True(Rules.Lists["animation"].Source!.AnimationScripts);
        Assert.Equal(("Animation", "Animation"), (Rules.Lists["animation"].Label, Rules.Lists["animation"].Kind));
        Assert.True(ListRules.Parse(FilesRules("""{ "role": "system", "sourceKind": "animationScripts" }""", ""))
            .Lists["nebula_file"].Source!.AnimationScripts);
        Assert.Contains("needs a role", Assert.Throws<InvalidDataException>(() => ListRules.Parse(
            FilesRules("""{ "sourceKind": "animationScripts" }""", ""))).Message);
        Assert.Contains("needs a role", Assert.Throws<InvalidDataException>(() => ListRules.Parse(
            FilesRules("""{ "role": "system", "sourceKind": "animationScripts", "sections": ["Animations"] }""", ""))).Message);
        Assert.Contains("is not known", Assert.Throws<InvalidDataException>(() => ListRules.Parse(
            FilesRules("""{ "role": "system", "sourceKind": "sounds" }""", ""))).Message);
    }

    /// <summary>Decision D267 of the M23 design: the categories of the Assets panel are rule data. Each category names
    /// a list of the rule data or a known kind, and a known split.</summary>
    [Fact]
    public void TheAssetCategoriesParse()
    {
        Assert.Equal(["groups", "solars", "ships", "asteroids", "equipment", "effects", "loadouts", "factions", "models", "prefabs"],
            Rules.AssetCategories.Select(c => c.Id));
        Assert.All(Rules.AssetCategories.Where(c => c.List != null), c => Assert.True(Rules.Lists.ContainsKey(c.List!), c.Id));
        Assert.Equal(("propGroups", null), (Rules.AssetCategories[0].Kind, Rules.AssetCategories[0].List));
        Assert.Equal(["sceneTemplates", null, null, "section", null, null, null, "folder", null],
            Rules.AssetCategories.Skip(1).Select(c => c.Split));
        Assert.Equal(("missionPrefabs", null), (Rules.AssetCategories[^1].Kind, Rules.AssetCategories[^1].List));

        string With(string category) => FilesRules("""{ "files": ".ini" }""", "")[..^1].TrimEnd() +
                                        $$""", "assetCategories": [ {{category}} ] }""";
        Assert.Equal("nebulae", Assert.Single(ListRules.Parse(With(
            """{ "id": "nebulae", "label": "Nebulae", "list": "nebula_file" }""")).AssetCategories).Id);
        foreach (var bad in new[]
                 {
                     """{ "id": "x", "label": "X", "list": "no_such_list" }""",
                     """{ "id": "x", "label": "X" }""",
                     """{ "id": "x", "label": "X", "kind": "propGroups", "list": "nebula_file" }""",
                     """{ "id": "x", "label": "X", "kind": "costumes" }""",
                     """{ "id": "x/y", "label": "X", "list": "nebula_file" }""",
                     """{ "id": "x", "label": "X", "list": "nebula_file", "split": "colors" }""",
                 })
            Assert.Throws<InvalidDataException>(() => ListRules.Parse(With(bad)));
    }

    /// <summary>
    /// The rule data of the builders of the agent tools (decisions D730 and D731 of the MCP1 design, section 9.3). The
    /// wreck takes the archetypes of the type mission_satellite, and each route template gives the keys of a zone of the
    /// engine schema. So does the death zone of the sun of a new system. The texts pass the STE lint, because the agent
    /// reads them. A template that gives a line that the builder writes, or that has no place for the label or the
    /// usage, does not load. Nor does a death zone without a size.
    /// </summary>
    [Fact]
    public void TheBuilderRulesParseAndTheirTextsPassTheSteLint()
    {
        var builders = Rules.Builders;
        var wreck = builders.Wreck!;

        Assert.Equal(["mission_satellite"], wreck.Types);
        Assert.Equal([new BuilderLine("visit", "16")], wreck.Lines);
        Assert.Equal(["patrol", "trade"], builders.Routes.Select(r => r.Usage));
        Assert.All(builders.Routes, r => Assert.Equal(750, r.Radius));
        Assert.Equal("attack_patrol", builders.Route("PATROL")!.Lines.Single(l => l.Key == "pop_type").Value);
        Assert.Null(builders.Route("mining"));
        Assert.All(wreck.Lines, l => Assert.True(Knows("system", "Object", l.Key), l.Key));
        Assert.All(builders.Routes.SelectMany(r => r.Lines), l => Assert.True(Knows("system", "zone", l.Key), l.Key));
        var sunZone = builders.SunZone!;
        Assert.Equal((10000f, 1000f), (sunZone.Size, sunZone.AtmosphereMargin));
        Assert.Equal([new BuilderLine("damage", "10000"), new BuilderLine("sort", "99.5"), new BuilderLine("density", "0"),
            new BuilderLine("relief_time", "0")], sunZone.Lines);
        Assert.All(sunZone.Lines, l => Assert.True(Knows("system", "zone", l.Key), l.Key));
        var texts = new[] { wreck.Help, wreck.Name, wreck.Info }.Concat(builders.Routes.Select(r => r.Help));
        Assert.Empty(texts.SelectMany(t => SteLint.Problems(t).Select(p => $"{p}: {t}")));

        string With(string builder) => FilesRules("""{ "files": ".ini" }""", "")[..^1].TrimEnd() +
                                       $$""", "connectionTypes": ["jump_gate"], "sceneBuilders": {{builder}} }""";
        const string route = """{ "key": "path_label" }, { "key": "usage" }""";
        Assert.Equal("trade", Assert.Single(ListRules.Parse(With(
            $$"""{ "routes": [ { "usage": "trade", "radius": 500, "help": "A route.", "lines": [ {{route}} ] } ] }"""))
            .Builders.Routes).Usage);
        Assert.Same(SceneBuilders.None, ListRules.Parse(FilesRules("""{ "files": ".ini" }""", "")).Builders);
        foreach (var bad in new[]
                 {
                     $$"""{ "routes": [ { "usage": "x", "radius": 500, "help": "A.", "lines": [ { "key": "usage" } ] } ] }""",
                     $$"""{ "routes": [ { "usage": "x", "radius": 0, "help": "A.", "lines": [ {{route}} ] } ] }""",
                     $$"""{ "routes": [ { "usage": "x", "radius": 5, "help": "A.", "lines": [ {{route}}, { "key": "size", "value": "1" } ] } ] }""",
                     $$"""{ "routes": [ { "usage": "x", "radius": 5, "help": "A.", "lines": [ {{route}}, { "key": "sort" } ] } ] }""",
                     $$"""{ "routes": [ { "usage": "x", "radius": 5, "help": "A.", "lines": [ {{route}}, { "key": "sort", "value": "1, 2" } ] } ] }""",
                     $$"""{ "routes": [ { "usage": "x", "radius": 5, "help": "A.", "lines": [ {{route}} ] }, { "usage": "X", "radius": 5, "help": "A.", "lines": [ {{route}} ] } ] }""",
                     """{ "wreck": { "help": "A.", "types": [], "name": "W", "info": "I." } }""",
                     """{ "wreck": { "help": "A.", "types": ["jump_gate"], "name": "W", "info": "I." } }""",
                     """{ "wreck": { "help": "A.", "types": ["x"], "name": "W", "info": "I.", "lines": [ { "key": "visit" } ] } }""",
                     """{ "wreck": { "help": "A.", "types": ["x"], "name": "W", "info": "I.", "lines": [ { "key": "loadout", "value": "a" } ] } }""",
                     """{ "system": { "sunDeathZone": { "size": 0, "atmosphereMargin": 1000 } } }""",
                     """{ "system": { "sunDeathZone": { "size": 10, "atmosphereMargin": -1 } } }""",
                     """{ "system": { "sunDeathZone": { "size": 10, "atmosphereMargin": 0, "lines": [ { "key": "damage" } ] } } }""",
                     """{ "system": { "sunDeathZone": { "size": 10, "atmosphereMargin": 0, "lines": [ { "key": "size", "value": "1" } ] } } }""",
                     """{ "system": { } }""",
                 })
            Assert.Throws<InvalidDataException>(() => ListRules.Parse(With(bad)));
    }

    /// <summary>
    /// The rule data of a new jump connection: the tunnel and the smallest distance from the center. It also has the
    /// lines and the traffic zone of each kind, and the loadout and the pilot of each house. Each line is a key of the
    /// engine schema. A name pattern without the system part does not load. Nor does a line that the builder writes, a
    /// traffic zone without a size or a house that repeats.
    /// </summary>
    [Fact]
    public void TheConnectionBuilderRulesParse()
    {
        var connection = Rules.Builders.Connection!;

        Assert.Equal(("gate_tunnel_bretonia", 50000f), (connection.Tunnel, connection.MinRadius));
        Assert.Equal(("jumpgate", 66145, "{system} Jump Gate", 4000f),
            (connection.Gate.Archetype, connection.Gate.Infocard, connection.Gate.Name, connection.Gate.TrafficSize));
        Assert.Equal(("jumphole", 66146, "{system} Jump Hole"),
            (connection.Hole.Archetype, connection.Hole.Infocard, connection.Hole.Name));
        Assert.Equal([new BuilderLine("jump_effect", "jump_effect_hole"), new BuilderLine("visit", "0")], connection.Hole.Lines);
        Assert.Equal("wormhole", connection.Hole.Traffic.Single(l => l.Key == "pop_type").Value);
        Assert.Equal("jumpgate", connection.Gate.Traffic.Single(l => l.Key == "pop_type").Value);
        Assert.Same(connection.Hole, connection.For(OpenLancer.Data.Editing.Universe.ConnectionKind.Hole));
        Assert.Equal(new HouseLoadout("br", "jumpgate_br_02", "pilot_solar_easiest"), connection.HouseOf("br_n_grp"));
        Assert.Equal("jumpgate_li_01", connection.HouseOf("LI_P_GRP")!.Loadout);
        Assert.Null(connection.HouseOf("fc_x_grp"));
        Assert.Null(connection.HouseOf(null));
        Assert.All(connection.Gate.Lines.Concat(connection.Hole.Lines), l => Assert.True(Knows("system", "Object", l.Key), l.Key));
        Assert.All(connection.Gate.Traffic.Concat(connection.Hole.Traffic),
            l => Assert.True(Knows("system", "zone", l.Key), l.Key));

        string With(string builder) => FilesRules("""{ "files": ".ini" }""", "")[..^1].TrimEnd() +
                                       $$""", "connectionTypes": ["jump_gate"], "sceneBuilders": { "connection": {{builder}} } }""";
        const string end = "\"archetype\": \"a\", \"infocard\": 1, \"name\": \"{system} Gate\", \"traffic\": { \"size\": 10 }";
        Assert.Equal("t", ListRules.Parse(With($$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end}} }, "hole": { {{end}} } }"""))
            .Builders.Connection!.Tunnel);
        foreach (var bad in new[]
                 {
                     $$"""{ "tunnel": "t, u", "minRadius": 1, "gate": { {{end}} }, "hole": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 0, "gate": { {{end}} }, "hole": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end.Replace("{system} ", "")}} }, "hole": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end.Replace("10", "0")}} }, "hole": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end}}, "lines": [ { "key": "loadout", "value": "x" } ] }, "hole": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end}}, "lines": [ { "key": "mass", "value": "1" } ] }, "hole": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end}}, "lines": [ { "key": "visit" } ] }, "hole": { {{end}} } }""",
                     $$"""{ "tunnel": "t", "minRadius": 1, "gate": { {{end}} }, "hole": { {{end}} }, "houses": [ { "house": "li", "loadout": "a", "pilot": "b" }, { "house": "LI", "loadout": "a", "pilot": "b" } ] }""",
                 })
            Assert.Throws<InvalidDataException>(() => ListRules.Parse(With(bad)));
    }

    /// <summary>
    /// The rule data of a new trade lane. It gives the archetype, the name, the infocard and the lines of a ring. It also
    /// gives the spacing with the retail range, the clearance, the lane zone, and the loadout and the pilot of each house.
    /// Each line is a key of the engine schema. A spacing outside the retail range does not load. Nor does a line that the builder
    /// writes, a ring line of another key, a zone without a width or a house that repeats.
    /// </summary>
    [Fact]
    public void TheLaneBuilderRulesParse()
    {
        var lane = Rules.Builders.Lane!;

        Assert.Equal(("Trade_Lane_Ring", 60245, 66170), (lane.Archetype, lane.Name, lane.Infocard));
        Assert.Equal((7500f, 5165f, 9445f, 2000f), (lane.Spacing, lane.RetailMin, lane.RetailMax, lane.Clearance));
        Assert.Equal([new BuilderLine("behavior", "NOTHING"), new BuilderLine("difficulty_level", "10")], lane.Lines);
        Assert.Equal((1000f, 500f), (lane.ZoneMargin, lane.ZoneWidth));
        Assert.Equal("major_tradelane", lane.Zone.Single(l => l.Key == "pop_type").Value);
        Assert.Equal(new HouseLoadout("li", "trade_lane_ring_li_01", "pilot_solar_hard"), lane.HouseOf("li_n_grp"));
        Assert.Equal("trade_lane_ring_co_01", lane.HouseOf("gd_bh_grp")!.Loadout);
        Assert.Null(lane.HouseOf("fc_x_grp"));
        Assert.All(lane.Lines, l => Assert.True(Knows("system", "Object", l.Key), l.Key));
        Assert.All(lane.Zone, l => Assert.True(Knows("system", "zone", l.Key), l.Key));

        string With(string builder) => FilesRules("""{ "files": ".ini" }""", "")[..^1].TrimEnd() +
                                       $$""", "connectionTypes": ["jump_gate"], "sceneBuilders": { "lane": {{builder}} } }""";
        const string head = "\"archetype\": \"r\", \"name\": 1, \"infocard\": 2, \"spacing\": 10, \"clearance\": 0";
        const string zone = "\"zone\": { \"margin\": 0, \"width\": 1 }";
        Assert.Equal(10f, ListRules.Parse(With($$"""{ {{head}}, "retailRange": [5, 20], {{zone}} }""")).Builders.Lane!.Spacing);
        foreach (var bad in new[]
                 {
                     $$"""{ {{head}}, "retailRange": [11, 20], {{zone}} }""",
                     $$"""{ {{head}}, "retailRange": [5], {{zone}} }""",
                     $$"""{ {{head.Replace("\"name\": 1", "\"name\": 0")}}, "retailRange": [5, 20], {{zone}} }""",
                     $$"""{ {{head.Replace("\"clearance\": 0", "\"clearance\": -1")}}, "retailRange": [5, 20], {{zone}} }""",
                     $$"""{ {{head}}, "retailRange": [5, 20], "zone": { "margin": 0, "width": 0 } }""",
                     $$"""{ {{head}}, "retailRange": [5, 20], {{zone}}, "lines": [ { "key": "pilot", "value": "p" } ] }""",
                     $$"""{ {{head}}, "retailRange": [5, 20], {{zone}}, "lines": [ { "key": "visit", "value": "0" } ] }""",
                     $$"""{ {{head}}, "retailRange": [5, 20], "zone": { "margin": 0, "width": 1, "lines": [ { "key": "lane_id", "value": "1" } ] } }""",
                     $$"""{ {{head}}, "retailRange": [5, 20], {{zone}}, "houses": [ { "house": "li", "loadout": "a", "pilot": "b" }, { "house": "LI", "loadout": "a", "pilot": "b" } ] }""",
                 })
            Assert.Throws<InvalidDataException>(() => ListRules.Parse(With(bad)));
    }

    /// <summary>
    /// The rule data of a new hole zone (content phase C7): the radius of a hole around an object, and the template of a
    /// hole of a nebula, of a field and of both. Each line is a key of the engine schema of a zone, and each help text
    /// passes the STE lint. A template without the hole bits of its kind does not load. Nor does a line without a value
    /// other than the nav map color of a nebula hole, a line that the builder writes, or an around size below 1.
    /// </summary>
    [Fact]
    public void TheHoleBuilderRulesParse()
    {
        var holes = Rules.Builders.Holes!;

        Assert.Equal(3000f, holes.Around);
        Assert.Equal([new BuilderLine("property_flags", "65536"), new BuilderLine("property_fog_color", null),
            new BuilderLine("edge_fraction", "0.2"), new BuilderLine("visit", "128"), new BuilderLine("sort", "99.5")],
            holes.Nebula.Lines);
        Assert.Equal([new BuilderLine("property_flags", "131072"), new BuilderLine("visit", "128"),
            new BuilderLine("sort", "99.5")], holes.Field.Lines);
        Assert.Equal("196608", holes.Both.Lines.Single(l => l.Key == "property_flags").Value);
        Assert.Same(holes.Both, holes.For(true, true));
        Assert.Same(holes.Nebula, holes.For(true, false));
        Assert.Same(holes.Field, holes.For(false, true));
        var kinds = new[] { holes.Nebula, holes.Field, holes.Both };
        Assert.All(kinds.SelectMany(k => k.Lines), l => Assert.True(Knows("system", "zone", l.Key), l.Key));
        Assert.Empty(kinds.Select(k => k.Help).SelectMany(t => SteLint.Problems(t).Select(p => $"{p}: {t}")));

        string With(string builder) => FilesRules("""{ "files": ".ini" }""", "")[..^1].TrimEnd() +
                                       $$""", "connectionTypes": ["jump_gate"], "sceneBuilders": { "holes": {{builder}} } }""";
        static string Kind(string flags, string more = "") =>
            $$"""{ "help": "A hole.", "lines": [ { "key": "property_flags", "value": "{{flags}}" }{{more}} ] }""";
        string Rule(string around = "1", string nebula = "65536", string field = "131072", string both = "196608",
            string nebulaMore = "", string fieldMore = "") =>
            $$"""{ "around": {{around}}, "nebula": {{Kind(nebula, nebulaMore)}}, "field": {{Kind(field, fieldMore)}}, "both": {{Kind(both)}} }""";
        Assert.Equal(1f, ListRules.Parse(With(Rule(nebulaMore: """, { "key": "property_fog_color" }"""))).Builders.Holes!.Around);
        foreach (var bad in new[]
                 {
                     Rule(around: "0"),
                     Rule(nebula: "131072"),
                     Rule(field: "196608"),
                     Rule(both: "65536"),
                     Rule(nebula: "x"),
                     Rule(fieldMore: """, { "key": "property_fog_color" }"""),
                     Rule(nebulaMore: """, { "key": "sort" }"""),
                     Rule(nebulaMore: """, { "key": "size", "value": "1" }"""),
                     """{ "around": 1, "nebula": { "help": "A.", "lines": [] }, "field": { "help": "A.", "lines": [] }, "both": { "help": "A.", "lines": [] } }""",
                 })
            Assert.Throws<InvalidDataException>(() => ListRules.Parse(With(bad)));
    }

    /// <summary>
    /// The template nebulae and asteroid fields of the agent tools (content phase C7): 12 rows with their kinds, their
    /// references, their shapes and their extents. A row of another kind, a reference with the prefix of the other kind,
    /// a shape that the kind does not take, an extent without three values above 0 and a repeated id do not load. The
    /// labels and the look sentences pass the STE lint, because the agent reads them.
    /// </summary>
    [Fact]
    public void TheVolumeTemplatesParse()
    {
        var templates = Rules.VolumeTemplates;

        Assert.Equal(["crow_nebula", "walker_nebula", "edge_cloud", "smog_cloud", "badlands_rocks", "rock_field",
            "debris_field", "ice_field", "lava_field", "mine_field", "gas_pocket", "gold_field"], templates.Select(t => t.Id));
        Assert.Equal(4, templates.Count(t => t.Kind == VolumeKind.Nebula));
        Assert.All(templates, t => Assert.StartsWith(t.Kind == VolumeKind.Nebula ? "nebula:" : "field:", t.Ref));
        Assert.Equal((LibreLancer.Data.Schema.Universe.ZoneShape.SPHERE, new System.Numerics.Vector3(200000)),
            (templates[0].Shape, templates[0].Extent));
        Assert.Empty(templates.SelectMany(t => new[] { t.Label, t.Look })
            .SelectMany(text => SteLint.Problems(text).Select(p => $"{p}: {text}")));
        Assert.Empty(ListRules.Parse(FilesRules("""{ "files": ".ini" }""", "")).VolumeTemplates);

        string With(params string[] rows) => FilesRules("""{ "files": ".ini" }""", "")[..^1].TrimEnd() +
                                             $$""", "volumeTemplates": [ {{string.Join(", ", rows)}} ] }""";
        static string Row(string id = "a", string kind = "nebula", string reference = "nebula:Zone_a",
            string shape = "sphere", string extent = "[1, 1, 1]") =>
            $$"""{ "id": "{{id}}", "label": "A", "kind": "{{kind}}", "ref": "{{reference}}", "look": "A cloud.", "shape": "{{shape}}", "extent": {{extent}} }""";
        var field = Assert.Single(ListRules.Parse(With(Row(kind: "asteroid_field", reference: "field:Zone_a", shape: "box")))
            .VolumeTemplates);
        Assert.Equal((VolumeKind.AsteroidField, LibreLancer.Data.Schema.Universe.ZoneShape.BOX), (field.Kind, field.Shape));
        foreach (var bad in new[]
                 {
                     With(Row(kind: "planet")),
                     With(Row(reference: "field:Zone_a")),
                     With(Row(reference: "nebula:")),
                     With(Row(shape: "box")),
                     With(Row(kind: "asteroid_field", reference: "field:Zone_a", shape: "ring")),
                     With(Row(extent: "[1, 1]")),
                     With(Row(extent: "[1, 0, 1]")),
                     With(Row(), Row()),
                 })
            Assert.Throws<InvalidDataException>(() => ListRules.Parse(bad));
    }

    [Fact]
    public void FolderAndFileClassParse()
    {
        var rules = ListRules.Parse(FilesRules(
            """{ "files": ".ini", "folder": "SOLAR\\NEBULA", "fileClass": "LibreLancer.Data.Schema.Universe.Nebula" }""",
            ""));
        var source = rules.Lists["nebula_file"].Source!;
        Assert.Equal([".ini"], source.Files!);
        Assert.Equal((@"SOLAR\NEBULA", typeof(Nebula)), (source.Folder, source.FileClassType));

        // A folder or a class needs a files list, and the class must be a [ParsedIni] class of the engine.
        Assert.Throws<InvalidDataException>(() => ListRules.Parse(FilesRules(
            """{ "role": "system", "sections": ["zone"], "folder": "SOLAR" }""", "")));
        Assert.Throws<InvalidDataException>(() => ListRules.Parse(FilesRules(
            """{ "files": ".ini", "fileClass": "LibreLancer.Data.Schema.Universe.Zone" }""", "")));
        Assert.Throws<InvalidDataException>(() => ListRules.Parse(FilesRules(
            """{ "files": ".ini", "fileClass": "No.Such.Class" }""", "")));

        // The retail lists of the nebula and asteroid files.
        Assert.Equal((@"SOLAR\NEBULA", typeof(Nebula)),
            (Rules.Lists["nebula_file"].Source!.Folder, Rules.Lists["nebula_file"].Source!.FileClassType));
        Assert.Equal((@"SOLAR\ASTEROIDS", typeof(AsteroidField)),
            (Rules.Lists["asteroid_file"].Source!.Folder, Rules.Lists["asteroid_file"].Source!.FileClassType));
    }

    /// <summary>
    /// The rules of the zone and the file of a nebula and a field (section 11 of the M22 design). A zone that the system
    /// does not have makes the engine drop the item. A file that does not exist makes the game crash while it loads the
    /// data. A section without a file line is dropped. NebulaRuleRetailTests proves the three effects.
    /// </summary>
    [Fact]
    public void TheZoneRulesHaveEvidence()
    {
        foreach (var (section, item) in new[] { ("Nebula", "nebula"), ("Asteroids", "asteroid field") })
        {
            var zone = Assert.Single(Rules.Rules("system", section, "zone"));
            Assert.Equal(["zone_of_system"], zone.Lists);
            Assert.Equal(("file", true, true, RuleEffect.Drop), (zone.Scope, zone.Closed, zone.Required, zone.Effect));
            Assert.Equal($"The game drops this {item}.", zone.ConsequenceText);
            Assert.Contains("GameItemDb.cs:", zone.Evidence);

            var file = Assert.Single(Rules.Rules("system", section, "file"));
            Assert.Equal((true, true, true, RuleEffect.LoadBreak), (file.Closed, file.Required, file.Exists, file.Effect));
            Assert.Equal(section == "Nebula" ? ["nebula_file"] : ["asteroid_file"], file.Lists);
            Assert.Equal("The game crashes when it loads the data.", file.ConsequenceText);
            Assert.Equal($"The game drops this {item}.", file.MissingText);
            Assert.Contains("FileSystem.cs:", file.Evidence);
        }
    }

    /// <summary>
    /// The new sources of milestone C6: the scope panels, the folders of the mods, the file sections and the first
    /// values of a files list, and a values list with more keys. Each needs the other fields that it reads.
    /// </summary>
    [Fact]
    public void TheVolumeSourcesParse()
    {
        var files = ListRules.Parse(FilesRules(
            """{ "files": ".ini", "folder": "SOLAR", "modFolders": true, "fileSections": ["Texture", "Shape"], "first": ["a.ini"] }""",
            "")).Lists["nebula_file"].Source!;
        Assert.True(files.ModFolders);
        Assert.Equal(["Texture", "Shape"], files.FileSections!);
        Assert.Equal(["a.ini"], files.First);
        foreach (var bad in new[]
                 {
                     """{ "role": "system", "sections": ["zone"], "modFolders": true }""",
                     """{ "files": ".ini", "modFolders": true }""",
                     """{ "files": ".ini", "folder": "SOLAR", "fileClass": "LibreLancer.Data.Schema.Universe.Nebula", "fileSections": ["Fog"] }""",
                     """{ "role": "system", "sections": ["zone"], "first": ["a"] }""",
                     """{ "role": "system", "scope": "panels", "values": { "section": "Texture", "key": "shape_name", "index": 0 } }""",
                     """{ "scope": "other", "sections": ["zone"] }""",
                 })
            Assert.Throws<InvalidDataException>(() => ListRules.Parse(FilesRules(bad, "")));

        var shapes = Rules.Lists["texture_shape"].Source!;
        Assert.Equal((true, true, null, "Texture"), (shapes.Panels, shapes.Scoped, shapes.Role, shapes.Values!.Value.Section));
        Assert.Equal(["shape_name", "tex_shape"], shapes.Values.Value.Keys);
        // Each [Shape] section of a shape file also gives a shape: its name line. Its texture is the name or the
        // texture_name line of the [Texture] before it.
        Assert.Equal(["Shape"], shapes.Sections);
        Assert.Equal(["name"], shapes.Keys!);
        Assert.Equal(["Texture", "Shape"], shapes.SectionTypes);
        Assert.Equal(["texture_name", "name"], Rules.Lists["texture_shape"].Detail);
        // A rule of a list of the scope panels needs the scope, and the scope needs such a list.
        var panels = """
            { "roles": { "field_files": { "fieldFiles": "Asteroids" } },
              "lists": [ { "id": "texture_shape", "label": "Shape", "source": { "scope": "panels",
                "values": { "section": "Texture", "keys": ["shape_name"], "index": 0 } } },
                { "id": "other", "label": "Other", "source": { "role": "field_files", "sections": ["Field"] } } ],
              "rules": [ { "role": "field_files", "section": "Band", "key": "shape", "list": "LIST"SCOPE } ] }
            """;
        Assert.True(ListRules.Parse(panels.Replace("LIST", "texture_shape").Replace("SCOPE", ", \"scope\": \"panels\""))
            .All[0].PanelsScope);
        Assert.Throws<InvalidDataException>(() => ListRules.Parse(panels.Replace("LIST", "texture_shape").Replace("SCOPE", "")));
        Assert.Throws<InvalidDataException>(() =>
            ListRules.Parse(panels.Replace("LIST", "other").Replace("SCOPE", ", \"scope\": \"panels\"")));
    }

    /// <summary>
    /// The lists and rules of the nebula and asteroid field files (section C.6 of the fields design). The effect of each
    /// closed rule follows the engine: a [TexturePanels] file that does not exist drops the item, an asteroid or a hole
    /// wall that does not exist crashes the game when it draws them, and the other values degrade the item.
    /// </summary>
    [Fact]
    public void TheVolumeFileRulesHaveTheirListsAndEffects()
    {
        (string Lists, string? Scope, bool Closed, bool Exists, RuleEffect Effect, DeleteAction OnDelete)
            Row(string role, string section, string key)
        {
            var rule = Assert.Single(Rules.Rules(role, section, key));
            return (string.Join(" ", rule.Lists), rule.Scope, rule.Closed, rule.Exists, rule.Effect, rule.OnDelete);
        }

        Assert.Equal(("asteroid asteroid_mine", null, true, false, RuleEffect.Crash, DeleteAction.Refuse),
            Row("field_files", "Cube", "asteroid"));
        Assert.Equal(("dynamic_asteroid", null, true, false, RuleEffect.Degrade, DeleteAction.Cascade),
            Row("field_files", "DynamicAsteroids", "asteroid"));
        Assert.Equal(("commodity", null, true, false, RuleEffect.Degrade, DeleteAction.Clear),
            Row("field_files", "LootableZone", "dynamic_loot_commodity"));
        Assert.Equal(("loot_crate", null, true, false, RuleEffect.Degrade, DeleteAction.Clear),
            Row("field_files", "LootableZone", "dynamic_loot_container"));
        foreach (var role in new[] { "nebula_files", "field_files" })
            Assert.Equal(("texture_panel_file", null, true, true, RuleEffect.Drop, DeleteAction.Clear),
                Row(role, "TexturePanels", "file"));
        foreach (var (role, section, key) in new[]
                 {
                     ("nebula_files", "Exterior", "shape"), ("nebula_files", "Exterior", "fill_shape"),
                     ("nebula_files", "Clouds", "puff_shape"), ("field_files", "Band", "shape"),
                     ("field_files", "AsteroidBillboards", "shape"),
                 })
            Assert.Equal(("texture_shape", "panels", true, false, RuleEffect.Degrade, DeleteAction.Clear),
                Row(role, section, key));
        Assert.Equal(("zone_shell", null, true, true, RuleEffect.Crash, DeleteAction.Clear),
            Row("nebula_files", "Exclusion Zones", "zone_shell"));
        // The fork does not read [ExclusionBand], so its rules are open.
        Assert.Equal(("texture_shape", "panels", false, false, RuleEffect.None, DeleteAction.Clear),
            Row("field_files", "ExclusionBand", "shape"));
        Assert.Equal(("zone_of_system", "owner", false, false, RuleEffect.None, DeleteAction.Cascade),
            Row("field_files", "ExclusionBand", "zone"));

        // The lists of the nebula and field files also read the folders of the mods.
        Assert.True(Rules.Lists["nebula_file"].Source!.ModFolders);
        Assert.True(Rules.Lists["asteroid_file"].Source!.ModFolders);
        Assert.Equal("asteroids", Rules.Lists["dynamic_asteroid"].Source!.Role);
        Assert.Equal(["DynamicAsteroid"], Rules.Lists["dynamic_asteroid"].Source!.Sections);
        Assert.Equal(["LootCrate"], Rules.Lists["loot_crate"].Source!.Sections);
        Assert.Equal(["Commodity"], Rules.Lists["commodity"].Source!.Sections);
        Assert.Equal((@"SOLAR\NEBULA", true, 6), (Rules.Lists["zone_shell"].Source!.Folder,
            Rules.Lists["zone_shell"].Source!.ModFolders, Rules.Lists["zone_shell"].Source!.First.Count));
    }

    [Fact]
    public void ARuleWithValuesGivesOneRuleForEachValue()
    {
        var gotos = Rules.Rules("system", "OBJECT", "GoTo");
        Assert.Equal([0, 1, 2], gotos.Select(r => r.Index));
        Assert.Equal(["System", "Exit object", "Tunnel"], gotos.Select(r => r.Label));
        Assert.Equal(0, gotos[1].SystemValue);
        Assert.True(gotos[1].Closed);
        Assert.False(gotos[2].Closed);
        Assert.Equal(["solar_archetype", "ship"], Assert.Single(Rules.Rules("loadouts", "Loadout", "archetype")).Lists);
        Assert.Empty(Rules.Rules("system", "Object", "no_such_key"));
    }
}

/// <summary>The files of the roles, as the engine finds them (section 20.1 item 2 of the M21 design).</summary>
public sealed class DataFilesTests
{
    private const string FreelancerIni = """
        [Freelancer]
        data path = ..\data

        [Data]
        solar = solar\solararch.ini
        SOLAR = solar\more_solar.ini
        stars = solar\first_stars.ini
        stars = solar\last_stars.ini
        explosions = fx\explosions.ini
        debris = fx\explosions.ini
        equipment = equipment\weapon_equip.ini
        WeaponModDB = equipment\WeaponModDB.ini
        universe = universe\universe.ini
        """;

    /// <summary>Install paths compare without letter case.</summary>
    private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;

    private static DataFiles Files(TestWorkspace ws, string freelancerIni)
    {
        ws.WriteBase(@"EXE\freelancer.ini", freelancerIni);
        return ws.Session("act").DataFiles;
    }

    [Fact]
    public void TheRolesGiveTheFilesAsTheEngineFindsThem()
    {
        using var ws = SystemWorkspace.Create();
        var files = Files(ws, FreelancerIni);

        // All entries of a name, in load order, without letter case.
        Assert.Equal([@"DATA\solar\solararch.ini", @"DATA\solar\more_solar.ini"], files.Paths("solar"), IgnoreCase);
        // The last entry of a name.
        Assert.Equal([@"DATA\solar\last_stars.ini"], files.Paths("stars"), IgnoreCase);
        // Fixed paths, relative to the data folder. The engine reads initialworld.ini without a [Data] entry.
        Assert.Equal([@"DATA\initialworld.ini"], files.Paths("groups"), IgnoreCase);
        Assert.Equal([@"DATA\MISSIONS\pilots_population.ini", @"DATA\MISSIONS\pilots_story.ini"], files.Paths("pilots"),
            IgnoreCase);
        // A data-only role: retail reads the file, the fork does not. The [Data] entry WeaponModDB does not count.
        Assert.Equal([@"DATA\EQUIPMENT\WeaponModDB.ini"], files.Paths("weapon_mod"), IgnoreCase);
        Assert.False(files.Engine("weapon_mod"));
        Assert.True(files.Engine("equipment"));
        // The universe and the system files.
        Assert.Equal([SystemWorkspace.UniversePath], files.Paths("universe"), IgnoreCase);
        Assert.Contains(SystemWorkspace.Li01Path, files.Paths("system"), StringComparer.OrdinalIgnoreCase);
        Assert.Empty(files.Paths("no_such_role"));
    }

    [Fact]
    public void APathCanHaveMoreThanOneRole()
    {
        using var ws = SystemWorkspace.Create();
        var files = Files(ws, FreelancerIni);

        Assert.Equal(["explosions"], files.RolesOf(@"data\FX\EXPLOSIONS.INI"));
        Assert.Equal(["system"], files.RolesOf(SystemWorkspace.Li01Path));
        Assert.Equal(["universe"], files.RolesOf(SystemWorkspace.UniversePath));
        Assert.Empty(files.RolesOf(@"DATA\solar\first_stars.ini"));
        Assert.Equal(["equipment"], files.RolesOf(@"DATA\EQUIPMENT\weapon_equip.ini"));
    }

    [Fact]
    public void TheLastEntryFallsBackToTheEngineDefault()
    {
        using var ws = SystemWorkspace.Create();
        var files = Files(ws, """
            [Freelancer]
            data path = ..\data

            [Data]
            solar = solar\solararch.ini
            """);

        Assert.Equal([@"DATA\SOLAR\stararch.ini"], files.Paths("stars"), IgnoreCase);
        Assert.Empty(files.Paths("bodyparts"));
        Assert.Empty(files.Paths("universe"));
    }
}
