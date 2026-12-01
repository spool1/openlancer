using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer.Data.Ini;
using UniverseSchema = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>The rules of the volume checks. Each rule has one place in the save gate or in the target checks.</summary>
internal enum VolumeRule
{
    /// <summary>A cube size below 1 after the game drops the fraction. An error.</summary>
    CubeSize,

    /// <summary>A zone name of a volume section with more than 63 characters. An error.</summary>
    ZoneName,

    /// <summary>A section that names shapes before <c>[TexturePanels]</c>, or in a file without
    /// <c>[TexturePanels]</c>.</summary>
    ShapesBeforePanels,

    /// <summary><c>[Field]</c> after a section that it tints.</summary>
    FieldAfterTinted,

    /// <summary>A key that OpenLancer Play needs is missing.</summary>
    PlayKey,

    /// <summary>A nebula file without <c>[Fog]</c>.</summary>
    NoFog,

    /// <summary>More shapes than the retail games keep.</summary>
    TooManyShapes,

    /// <summary>Fewer weights than shapes, or no weights.</summary>
    Weights,

    /// <summary>A nebula hole that is not a sphere.</summary>
    HoleNotSphere,

    /// <summary>A nebula hole whose center is not deep in the nebula.</summary>
    HoleDepth,

    /// <summary>A nebula hole without an edge fraction.</summary>
    HoleEdge,

    /// <summary>Holes of one nebula with one wall model and other wall values.</summary>
    SharedWall,

    /// <summary>A wall value of a nebula hole without a wall model before it in its hole.</summary>
    LooseWallValue,

    /// <summary>A nebula zone that is a box, a cylinder or a ring.</summary>
    NebulaShape,

    /// <summary>A field zone with a band or far asteroids that is a box, a cylinder or a ring.</summary>
    FieldShape,

    /// <summary>A size line with fewer values than the shape uses.</summary>
    SizeValues,

    /// <summary>More cube places near the player than the retail fields have.</summary>
    CubeCount,

    /// <summary>More far asteroids than the retail fields have.</summary>
    Billboards,

    /// <summary>More outer puffs in one system than OpenLancer Play draws.</summary>
    OuterPuffs,

    /// <summary>A <c>fog_enabled</c> line with a value that is 0 as an integer. A missing line is a
    /// <see cref="PlayKey"/> problem.</summary>
    FogOff,

    /// <summary>A volume file of the active mod that no section names.</summary>
    UnusedFile,

    /// <summary><c>exclude_dynamic_asteroids</c> on a hole that is not a sphere or an ellipsoid.</summary>
    MovingRocksHole,

    /// <summary>Far asteroids without <c>[Field]</c> with a fill distance of 1 or more. An error.</summary>
    BillboardsNeedField,

    /// <summary>Mining loot in a field without moving asteroids.</summary>
    LootWithoutRocks,
}

/// <summary>One problem of the volume rules on the sections of a layer.</summary>
/// <param name="Error">True for a rule that can stop the save. The layer decides the severity.</param>
/// <param name="Path">The install path of the file of the section.</param>
/// <param name="Section">The section of the problem.</param>
/// <param name="EntryIndex">The index of the line of the problem in its section, or -1.</param>
internal sealed record VolumeFinding(VolumeRule Rule, bool Error, string Path, SectionIdentity Section, string? Key,
    int EntryIndex, string Message)
{
    /// <summary>
    /// Tells two problems apart. It is the same in two layers for the same problem. It leaves out the line index,
    /// because a line before the problem can change in the other layer. The message names the hole of a problem on a
    /// line of <c>[Exclusion Zones]</c>.
    /// </summary>
    public string CompareKey => $"{Rule}|{Path.ToLowerInvariant()}|{Section}|{Key?.ToLowerInvariant()}|{Message}";
}

/// <summary>The sections of a nebula file or of an asteroid field file in one layer.</summary>
internal sealed class VolumeFile(bool nebula, string path, IReadOnlyList<Section> sections)
{
    public bool Nebula => nebula;
    public string Path => path;
    public IReadOnlyList<Section> Sections => sections;
    public SectionIdentity[] Ids { get; } = SectionIdentity.Identify(sections);

    /// <summary>The index of the first section of a type, or -1.</summary>
    public int IndexOf(string type)
    {
        for (var i = 0; i < sections.Count; i++)
        {
            if (VolumeChecks.Is(sections[i].Name, type))
                return i;
        }
        return -1;
    }

    /// <summary>The indexes of the sections of a type, in file order.</summary>
    public IEnumerable<int> All(string type) =>
        Enumerable.Range(0, sections.Count).Where(i => VolumeChecks.Is(sections[i].Name, type));
}

/// <summary>The sections of a system file in one layer, with its zones.</summary>
internal sealed class VolumeSystem
{
    private readonly Dictionary<string, Section> zones = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="name">The nickname of the system, or null for the name of its file.</param>
    public VolumeSystem(string path, IReadOnlyList<Section> sections, string? name = null)
    {
        Path = path;
        Name = name ?? SceneSections.FileName(path);
        Sections = sections;
        Ids = SectionIdentity.Identify(sections);
        foreach (var section in sections.Where(s => VolumeChecks.Is(s.Name, SceneSections.ZoneType)))
        {
            if (VolumeChecks.Value(section, "nickname") is { } nickname)
                zones.TryAdd(nickname, section);
        }
    }

    public string Path { get; }

    /// <summary>The name of the system in the messages.</summary>
    public string Name { get; }

    public IReadOnlyList<Section> Sections { get; }
    public SectionIdentity[] Ids { get; }

    /// <summary>The zone with a nickname, without letter case, or null.</summary>
    public Section? Zone(string? nickname) => nickname != null ? zones.GetValueOrDefault(nickname) : null;

    /// <summary>The indexes of the <c>[Nebula]</c> and <c>[Asteroids]</c> sections, in file order.</summary>
    public IEnumerable<int> Volumes =>
        Enumerable.Range(0, Sections.Count).Where(i => VolumeChecks.KindOf(Sections[i].Name) != null);
}

internal static partial class VolumeChecks
{
    /// <summary>The most characters of a zone name that the game reads from a volume section.</summary>
    public const int ZoneNameLength = 63;

    /// <summary>The most far asteroids of a retail field.</summary>
    public const int RetailMaxBillboards = 1000;

    /// <summary>
    /// The most outer puffs that OpenLancer Play draws in one system. Its quad buffer holds 400 quads, and the fill of
    /// the nebulae takes 3 of them. A nebula whose puffs do not fit gets no outer puffs.
    /// </summary>
    public const int MaxOuterPuffs = 396;

    /// <summary>The rules that also run on the merged files of a retail target (see
    /// <see cref="Validation.TargetChecks"/>).</summary>
    public static readonly IReadOnlySet<VolumeRule> TargetRules = new HashSet<VolumeRule>
    {
        VolumeRule.ShapesBeforePanels, VolumeRule.FieldAfterTinted, VolumeRule.TooManyShapes, VolumeRule.Weights,
        VolumeRule.HoleNotSphere, VolumeRule.HoleDepth, VolumeRule.HoleEdge, VolumeRule.SharedWall,
        VolumeRule.NebulaShape, VolumeRule.FieldShape, VolumeRule.Billboards, VolumeRule.FogOff,
        VolumeRule.MovingRocksHole, VolumeRule.LootWithoutRocks,
    };

    private const string ExclusionKey = "exclusion";

    /// <summary>The kind of a section type of a system file: true for <c>[Nebula]</c>, false for
    /// <c>[Asteroids]</c>, else null.</summary>
    public static bool? KindOf(string type) =>
        Is(type, "Nebula") ? true : Is(type, "Asteroids") ? false : null;

    /// <summary>
    /// The problems of the sections of a volume file that its kind gives. They read only the file: the cube size, the
    /// order of the sections, the keys that OpenLancer Play needs, the shapes and their weights, the walls of the
    /// holes, the far asteroids, the fog switch and the mining loot.
    /// </summary>
    /// <param name="isMovingAsteroid">True for a name of a moving asteroid archetype, or null to take each
    /// name.</param>
    public static IEnumerable<VolumeFinding> FileFindings(VolumeFile file, Func<string, bool>? isMovingAsteroid)
    {
        var findings = new List<VolumeFinding>();
        var sections = file.Sections;
        void Add(VolumeRule rule, int index, string? key, string message, int entry = -1, bool error = false) =>
            findings.Add(new VolumeFinding(rule, error, file.Path, file.Ids[index], key, entry, message));

        var panels = file.IndexOf(VolumeSections.PanelsType);
        var field = file.IndexOf(VolumeSections.FieldType);
        var cloudsSeen = false;
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (VolumeSections.Find(file.Nebula, section.Name) is not { } info)
                continue;
            // The retail games find the shapes only in the shape files of [TexturePanels] that they read before.
            if (info.NamesShapes && (panels < 0 || panels > i) &&
                section.FirstOrDefault(e => info.Key(e.Name) is { NamesShape: true } && e.Count > 0) is { } shape)
                Add(VolumeRule.ShapesBeforePanels, i, shape.Name, panels < 0
                    ? $"[{section.Name}] names a shape, but the file has no [{VolumeSections.PanelsType}]. The retail " +
                      $"games find no shape for it, so they draw nothing for it. Add [{VolumeSections.PanelsType}] with " +
                      $"a shape file before [{section.Name}]."
                    : $"[{section.Name}] comes before [{VolumeSections.PanelsType}]. The retail games find no shape for " +
                      $"it, so they draw nothing for it. Move [{VolumeSections.PanelsType}] before [{section.Name}].");
            if (info.TintedByField && field > i)
                Add(VolumeRule.FieldAfterTinted, field, null,
                    $"[{VolumeSections.FieldType}] comes after [{section.Name}]. The retail games do not tint " +
                    $"[{section.Name}] with the colors of the field. Move [{VolumeSections.FieldType}] before " +
                    $"[{section.Name}].");
            // The engine reads only the first [Clouds].
            var isClouds = Is(section.Name, "Clouds");
            if (!isClouds || !cloudsSeen)
                PlayKeys(file, i, info, Add);
            cloudsSeen |= isClouds;
            foreach (var key in info.Keys.Where(k => k.Weights != null))
                ShapeWeights(section, i, key, Add);
        }

        if (file.Nebula)
        {
            // The engine reads the last [Fog].
            if (file.All(VolumeSections.FogType).DefaultIfEmpty(-1).Last() is var fog and >= 0)
                FogSwitch(sections[fog], fog, Add);
            foreach (var i in file.All(ExclusionHoles.SectionType))
            {
                SharedWalls(file, i, Add);
                LooseWallValues(file, i, Add);
            }
            return findings;
        }

        if (field >= 0 && Last(sections[field], "cube_size") is { Count: > 0 } size && size[0].TryToSingle(out var cube) &&
            Math.Truncate(cube) < 1)
            Add(VolumeRule.CubeSize, field, "cube_size",
                $"The cube size {Text(size[0])} is below 1. The game drops the fraction, and with a cube size of 0 the " +
                "retail games stop responding in this field. Set a cube size of 1 or more.", error: true);
        foreach (var i in file.All(VolumeSections.BillboardsType))
        {
            if (field < 0 || Last(sections[field], "fill_dist") is { Count: > 0 } fill && fill[0].TryToSingle(out var distance) &&
                Math.Truncate(distance) < 1)
                Add(VolumeRule.BillboardsNeedField, i, null,
                    $"[{VolumeSections.BillboardsType}] needs [{VolumeSections.FieldType}] with a fill distance of 1 or " +
                    "more. Each retail field has it, and the retail result without it is not known. OpenLancer Play " +
                    "draws no far asteroids in this field. " + (field < 0
                        ? $"Add [{VolumeSections.FieldType}] with a fill distance of 1 or more."
                        : $"Set the fill distance of [{VolumeSections.FieldType}] to 1 or more."), error: true);
            if (Last(sections[i], "count") is { Count: > 0 } count && count[0].TryToSingle(out var billboards) &&
                billboards > RetailMaxBillboards)
                Add(VolumeRule.Billboards, i, "count",
                    $"The field has {Text(count[0])} far asteroids. No retail field has more than {RetailMaxBillboards}. " +
                    "Test the field in the retail games.");
        }
        var loot = file.IndexOf(VolumeSections.LootType);
        if (loot >= 0 && !file.All(VolumeSections.MovingType).Any(i => MovesRocks(sections[i], isMovingAsteroid)))
            Add(VolumeRule.LootWithoutRocks, loot, null, LootWithoutRocksText);
        return findings;
    }

    /// <summary>
    /// The problems of one <c>[Nebula]</c> or <c>[Asteroids]</c> section of a system file with its file: the length of
    /// its zone name, the shape and the size of its zone, a nebula file without <c>[Fog]</c>, and the zones of its
    /// holes.
    /// </summary>
    /// <param name="index">The index of the volume section in the system file.</param>
    /// <param name="file">The file of the volume, or null when it does not exist.</param>
    public static IEnumerable<VolumeFinding> VolumeFindings(VolumeSystem system, int index, VolumeFile? file)
    {
        var findings = new List<VolumeFinding>();
        var volume = system.Sections[index];
        if (KindOf(volume.Name) is not { } nebula)
            return findings;
        void Add(VolumeRule rule, string key, string message, bool error = false) =>
            findings.Add(new VolumeFinding(rule, error, system.Path, system.Ids[index], key, -1, message));

        var zoneName = Value(volume, "zone");
        if (zoneName is { Length: > ZoneNameLength })
            Add(VolumeRule.ZoneName, "zone",
                $"The zone name '{zoneName}' has {zoneName.Length} characters. The game reads at most " +
                $"{ZoneNameLength}, so it does not find the zone and can stop when the player enters the system. " +
                $"Give the zone a name of {ZoneNameLength} characters or fewer.", error: true);

        var zone = system.Zone(zoneName);
        UniverseSchema.ZoneShape? shape = zone == null ? null : ShapeOf(zone);
        if (shape is UniverseSchema.ZoneShape.BOX or UniverseSchema.ZoneShape.CYLINDER or UniverseSchema.ZoneShape.RING)
        {
            var word = Word(shape.Value);
            if (nebula)
                Add(VolumeRule.NebulaShape, "zone",
                    $"The zone '{zoneName}' of this nebula is a {word}. No retail nebula has a {word} zone. OpenLancer " +
                    "Play draws no cloud outside it, and the result in the retail games is not known. Use a sphere or " +
                    "an ellipsoid.");
            else if (file != null && (file.IndexOf("Band") >= 0 || file.IndexOf(VolumeSections.BillboardsType) >= 0))
                Add(VolumeRule.FieldShape, "zone",
                    $"The zone '{zoneName}' of this asteroid field is a {word}. OpenLancer Play draws no band for a " +
                    $"{word} field, and it draws the far asteroids in the wrong place. The cube asteroids are correct. " +
                    "Use a sphere or an ellipsoid for a field with a band or far asteroids.");
        }
        if (zone != null && SizeProblem(zone, zoneName!) is { } size)
            Add(VolumeRule.SizeValues, "zone", size);
        if (file == null)
            return findings;
        if (nebula && file.IndexOf(VolumeSections.FogType) < 0)
            Add(VolumeRule.NoFog, "file",
                $"The nebula file {file.Path} has no [{VolumeSections.FogType}]. OpenLancer Play drops this nebula. " +
                $"The retail games use a fog distance of 10000. Add a [{VolumeSections.FogType}] section.");

        var volumeZone = zone == null ? null : ZoneShapes.Read(zone);
        foreach (var i in file.All(ExclusionHoles.SectionType))
            Holes(system, file, i, volumeZone, findings);
        return findings;
    }

    /// <summary>
    /// The outer puffs of the nebulae of a system. OpenLancer Play draws up to three rings of <c>max_bits</c> puffs
    /// around each nebula with outer puff shapes and a sphere or an ellipsoid zone. Each nebula that adds puffs gets
    /// the problem when the sum passes <see cref="MaxOuterPuffs"/>.
    /// </summary>
    /// <param name="fileOf">The file of a volume section by its index, or null.</param>
    public static IEnumerable<VolumeFinding> SystemFindings(VolumeSystem system, Func<int, VolumeFile?> fileOf)
    {
        var total = 0;
        var nebulae = new List<int>();
        foreach (var i in system.Volumes.Where(i => KindOf(system.Sections[i].Name) == true))
        {
            if (fileOf(i) is not { } file || file.IndexOf("Exterior") < 0)
                continue;
            var section = file.Sections[file.IndexOf("Exterior")];
            if (!section.Any(e => Is(e.Name, "shape") && e.Count > 0) ||
                Last(section, "max_bits") is not { Count: > 0 } bits || !bits[0].TryToSingle(out var most) || most <= 0)
                continue;
            var zone = system.Zone(Value(system.Sections[i], "zone"));
            if (zone == null || ShapeOf(zone) is not (UniverseSchema.ZoneShape.SPHERE or UniverseSchema.ZoneShape.ELLIPSOID))
                continue;
            total += 3 * (int)most;
            nebulae.Add(i);
        }
        if (total <= MaxOuterPuffs)
            return [];
        return nebulae.Select(i => new VolumeFinding(VolumeRule.OuterPuffs, false, system.Path, system.Ids[i], "file", -1,
            $"The nebulae of {system.Name} draw up to {total} outer puffs. OpenLancer Play draws at most {MaxOuterPuffs} " +
            "outer puffs in one system, so it can leave out the outer puffs of a nebula. Set a lower max_bits in the " +
            "[Exterior] of a nebula file."));
    }

    /// <summary>The problems of the keys that OpenLancer Play needs in a section (see
    /// <see cref="VolumeKey.PlayNeeds"/>).</summary>
    private static void PlayKeys(VolumeFile file, int index, VolumeSection info,
        Action<VolumeRule, int, string?, string, int, bool> add)
    {
        var section = file.Sections[index];
        var what = file.Nebula ? "nebula" : "asteroid field";
        foreach (var key in info.Keys.Where(k => k.PlayNeeds))
        {
            if (key.NeededWith != null && !section.Any(e => Is(e.Name, key.NeededWith) && e.Count > 0))
                continue;
            var line = Last(section, key.Name);
            if (line != null && line.Count >= key.Values)
                continue;
            var retail = key.RetailDefault is { } value ? $"The retail games use {value}." : "The retail games use a default value.";
            add(VolumeRule.PlayKey, index, key.Name, line == null || line.Count == 0
                ? $"[{section.Name}] has no '{key.Name}'. OpenLancer Play drops this {what}. {retail} Add a " +
                  $"'{key.Name}' line."
                : $"'{key.Name}' of [{section.Name}] has {Count(line.Count, "value")}, and OpenLancer Play needs {key.Values}. " +
                  $"OpenLancer Play drops this {what}. Give {key.Values} values.", -1, false);
        }
    }

    /// <summary>
    /// The problem of the fog switch of the <c>[Fog]</c> that the engine reads. The engine reads the last line with a
    /// value as an integer, and it shows the fog only when the value is not 0. So a missing line also shows no fog. The
    /// retail games do not read the key and always show the fog. A missing line is a key that OpenLancer Play needs,
    /// so only the save checks give it.
    /// </summary>
    private static void FogSwitch(Section fog, int index, Action<VolumeRule, int, string?, string, int, bool> add)
    {
        const string key = VolumeSections.FogSwitch;
        const string retail = $"The retail games do not read {key} and always show the fog.";
        var line = fog.LastOrDefault(e => Is(e.Name, key) && e.Count > 0);
        if (line == null)
            add(VolumeRule.PlayKey, index, key,
                $"[{fog.Name}] has no {key} line, so OpenLancer Play shows no fog. {retail} Add {key} = 1.", -1, false);
        else if (line[0].ToInt32() == 0)
            add(VolumeRule.FogOff, index, key,
                $"With {key} = {Text(line[0])}, OpenLancer Play shows no fog. {retail} Set {key} = 1. To thin the fog, " +
                "set a larger fog distance.", -1, false);
    }

    /// <summary>The problems of the shapes and the weights of a shape key.</summary>
    private static void ShapeWeights(Section section, int index, VolumeKey key,
        Action<VolumeRule, int, string?, string, int, bool> add)
    {
        var shapes = section.Count(e => Is(e.Name, key.Name) && e.Count > 0);
        if (shapes == 0)
            return;
        if (shapes > VolumeSections.MaxShapes)
            add(VolumeRule.TooManyShapes, index, key.Name,
                $"[{section.Name}] has {shapes} {key.Name} lines. The retail games use the first {VolumeSections.MaxShapes} " +
                $"and ignore the others. Remove the lines after the first {VolumeSections.MaxShapes}.", -1, false);
        var weights = Last(section, key.Weights!);
        if (weights == null)
            add(VolumeRule.Weights, index, key.Name,
                $"[{section.Name}] has no {key.Weights} line. The retail games give each shape the weight 1. OpenLancer " +
                "Play gives each shape the weight 0, so it draws none of them. Give one weight for each shape.", -1, false);
        else if (weights.Count < shapes)
            add(VolumeRule.Weights, index, key.Weights!,
                $"[{section.Name}] has {Count(weights.Count, "weight")} for {shapes} shapes. The retail games and OpenLancer " +
                "Play give the other shapes the weight 0, so they do not draw them. Give one weight for each shape.", -1, false);
    }

    /// <summary>The holes of a nebula that use one wall model with other wall values. The retail games give each hole
    /// with the model the values of the last such hole.</summary>
    private static void SharedWalls(VolumeFile file, int index, Action<VolumeRule, int, string?, string, int, bool> add)
    {
        var lines = SectionRuns.Lines(file.Sections[index]);
        var walls = new List<(string Zone, string Model, int Line, string Values)>();
        foreach (var (first, count) in SectionRuns.Of(lines, HoleStarts))
        {
            var run = lines.Skip(first).Take(count).ToList();
            var shell = run.FindLastIndex(e => Is(e.Name, ExclusionHoles.WallKey) && e.Count > 0);
            if (shell < 0)
                continue;
            var values = string.Join("|", ExclusionHoles.WallValueKeys.Select(k =>
                run.LastOrDefault(e => Is(e.Name, k)) is { } line ? string.Join(",", line.Select(Text)) : "").Select(v => v.ToLowerInvariant()));
            walls.Add((Text(lines[first].FirstOrDefault()), Text(run[shell][0]), first + shell, values));
        }
        foreach (var group in walls.GroupBy(w => w.Model, StringComparer.OrdinalIgnoreCase))
        {
            var last = group.Last();
            foreach (var wall in group.Where(w => w.Values != last.Values))
                add(VolumeRule.SharedWall, index, ExclusionHoles.WallKey,
                    $"The holes '{wall.Zone}' and '{last.Zone}' use the wall {wall.Model} with other values. The retail " +
                    $"games give both holes the values of '{last.Zone}'. Give both holes the same wall values, or use " +
                    "another wall model.", wall.Line, false);
        }
    }

    /// <summary>
    /// The wall values of the holes of a nebula without a wall model before them in their hole (see
    /// <see cref="ExclusionHoles.LooseWallValues"/>). The retail games give such a value to the current wall model,
    /// which is the model of an earlier hole, or they ignore it. OpenLancer Play gives each hole its own values, and
    /// draws a wall only for a hole with a model.
    /// </summary>
    private static void LooseWallValues(VolumeFile file, int index, Action<VolumeRule, int, string?, string, int, bool> add)
    {
        var lines = SectionRuns.Lines(file.Sections[index]);
        static bool HasValue(Entry e) => e.Count > 0 && Text(e[0]).Length > 0;
        // The current wall model of the retail games: the hole and the model of the last zone_shell line.
        (string Zone, string Model)? current = null;
        foreach (var (first, count) in SectionRuns.Of(lines, HoleStarts))
        {
            var run = lines.Skip(first).Take(count).ToList();
            var zone = Text(run[0].FirstOrDefault());
            var hasWall = run.Any(e => Is(e.Name, ExclusionHoles.WallKey) && HasValue(e));
            foreach (var i in ExclusionHoles.LooseWallValues(run.Select(e => (e.Name, HasValue(e))).ToList()))
            {
                var key = run[i].Name;
                // A zone_shell line without a value before the value clears the current model.
                var model = run.Take(i).Any(e => Is(e.Name, ExclusionHoles.WallKey)) ? null : current;
                add(VolumeRule.LooseWallValue, index, key,
                    (hasWall
                        ? $"The hole '{zone}' has {key} before its wall model. "
                        : $"The hole '{zone}' has {key} but no wall model. ") +
                    (model is { } earlier
                        ? $"The retail games give the value to the wall {earlier.Model} of the hole '{earlier.Zone}'. "
                        : "The retail games ignore the value. ") +
                    (hasWall
                        ? $"OpenLancer Play gives it to the wall of this hole. Move {key} after {ExclusionHoles.WallKey}."
                        : $"OpenLancer Play ignores it. Add a {ExclusionHoles.WallKey} line before {key}, or remove {key}."),
                    first + i, false);
            }
            if (run.LastOrDefault(e => Is(e.Name, ExclusionHoles.WallKey)) is { } last)
                current = HasValue(last) ? (zone, Text(last[0])) : null;
        }
    }

    /// <summary>The keys that start a hole.</summary>
    private static readonly string[] HoleStarts = ["exclusion", "exclude"];

    /// <summary>The problems of the zones of the holes of a volume.</summary>
    private static void Holes(VolumeSystem system, VolumeFile file, int index, UniverseSchema.Zone? volumeZone,
        List<VolumeFinding> findings)
    {
        var lines = SectionRuns.Lines(file.Sections[index]);
        void Add(VolumeRule rule, string key, int line, string message) =>
            findings.Add(new VolumeFinding(rule, false, file.Path, file.Ids[index], key, line, message));
        foreach (var (first, count) in SectionRuns.Of(lines, HoleStarts))
        {
            var name = Text(lines[first].FirstOrDefault());
            if (system.Zone(name) is not { } zone)
                continue;
            if (SizeProblem(zone, name) is { } size)
                Add(VolumeRule.SizeValues, ExclusionKey, first, size);
            var shape = ShapeOf(zone);
            if (!file.Nebula)
            {
                var exclude = lines.Skip(first).Take(count).ToList()
                    .FindLastIndex(e => Is(e.Name, "exclude_dynamic_asteroids") && e.Count > 0);
                if (exclude >= 0 && lines[first + exclude][0].TryToSingle(out var on) && on != 0 &&
                    shape is not (UniverseSchema.ZoneShape.SPHERE or UniverseSchema.ZoneShape.ELLIPSOID))
                    Add(VolumeRule.MovingRocksHole, "exclude_dynamic_asteroids", first + exclude,
                        $"The hole '{name}' is {Article(shape)}. The retail games remove moving asteroids only in a " +
                        "sphere or an ellipsoid hole, so moving asteroids still fly in this hole. Make the hole a " +
                        "sphere or an ellipsoid, or remove exclude_dynamic_asteroids.");
                continue;
            }
            if (shape != UniverseSchema.ZoneShape.SPHERE)
                Add(VolumeRule.HoleNotSphere, ExclusionKey, first,
                    $"The hole '{name}' is {Article(shape)}. The retail games log a data error for a nebula hole that is " +
                    "not a sphere. Make the hole a sphere.");
            if (Last(zone, "edge_fraction") == null)
                Add(VolumeRule.HoleEdge, ExclusionKey, first,
                    $"The hole '{name}' has no edge fraction. The retail games log a data error, and the fog does not " +
                    "fade at the edge of the hole. Give the zone of the hole an edge fraction, for example 0.2.");
            if (volumeZone == null || ZoneShapes.Read(zone) is not { } hole)
                continue;
            var depth = ZoneShapes.Immersion(volumeZone, hole.Pos ?? Vector3.Zero);
            if (depth >= 1)
                continue;
            Add(VolumeRule.HoleDepth, ExclusionKey, first, depth > 0
                ? $"The center of the hole '{name}' is in the fade band of the nebula. The retail games log a data " +
                  "error, but the hole works. Move the hole deeper into the nebula."
                : $"The center of the hole '{name}' is outside the nebula. The retail games skip this hole. Move the " +
                  "hole into the nebula.");
        }
    }

    /// <summary>The problem of a size line with fewer values than the shape of the zone uses, or null. The retail games
    /// read 0 for each missing value. A zone without a size line has no problem here.</summary>
    private static string? SizeProblem(Section zone, string name)
    {
        if (Last(zone, "size") is not { } line)
            return null;
        var shape = ShapeOf(zone);
        var needed = shape switch
        {
            UniverseSchema.ZoneShape.SPHERE => 1,
            UniverseSchema.ZoneShape.CYLINDER => 2,
            _ => 3,
        };
        if (line.Count >= needed)
            return null;
        return $"The zone '{name}' is {Article(shape)} with {Count(line.Count, "size value")}, but {Article(shape)} uses " +
               $"{needed}. The retail games read 0 for each missing value. Give {needed} size values.";
    }

    /// <summary>The start of the problem of mining loot in a field without moving asteroids. The plans of the asteroids
    /// and of the loot give it as a warning too, with the agent tool that adds moving asteroids.</summary>
    internal const string LootWithoutRocksStart =
        "This field has loot but no moving asteroids. Only the small moving asteroids drop loot, so the retail games " +
        "drop nothing in this field.";

    /// <summary>The problem of mining loot in a field without moving asteroids.</summary>
    internal const string LootWithoutRocksText =
        $"{LootWithoutRocksStart} Add a [{VolumeSections.MovingType}] section with a listed asteroid and a count.";

    /// <summary>True when a <c>[DynamicAsteroids]</c> section adds moving asteroids: it names a listed archetype and
    /// has a count above 0.</summary>
    internal static bool MovesRocks(Section section, Func<string, bool>? isMovingAsteroid) =>
        Value(section, "asteroid") is { } asteroid && (isMovingAsteroid?.Invoke(asteroid) ?? true) &&
        Last(section, "count") is { Count: > 0 } count && count[0].TryToSingle(out var value) && value > 0;

    /// <summary>The shape of a zone from its last shape line. A zone without a shape, or with a shape that the engine
    /// does not know, is a sphere.</summary>
    internal static UniverseSchema.ZoneShape ShapeOf(Section zone) =>
        Value(zone, "shape") is { } text && Enum.TryParse<UniverseSchema.ZoneShape>(text, true, out var shape) &&
        Enum.IsDefined(shape)
            ? shape
            : UniverseSchema.ZoneShape.SPHERE;

    /// <summary>The shape in plain words, for example "box".</summary>
    private static string Word(UniverseSchema.ZoneShape shape) => shape.ToString().ToLowerInvariant();

    /// <summary>The shape in plain words with its article, for example "an ellipsoid".</summary>
    private static string Article(UniverseSchema.ZoneShape shape) => SceneSections.WithArticle(Word(shape));

    /// <summary>A count and a noun, for example "1 size value" or "2 size values".</summary>
    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    /// <summary>The last line of a key, or null.</summary>
    internal static Entry? Last(Section section, string key) => section.LastOrDefault(e => Is(e.Name, key));

    /// <summary>The first value of the last line of a key, trimmed, or null when it is empty.</summary>
    internal static string? Value(Section section, string key) =>
        Last(section, key) is { Count: > 0 } line && Text(line[0]) is { Length: > 0 } value ? value : null;

    /// <summary>A value as text, trimmed, or an empty text.</summary>
    private static string Text(ValueBase? value) => value?.ToString()?.Trim() ?? "";

    internal static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
