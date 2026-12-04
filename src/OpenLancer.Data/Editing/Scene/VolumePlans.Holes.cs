using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;
using UniverseSchema = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Data.Editing.Scene;

// The plans of the holes and of the nav map look (content phase C7). The lines of a hole come in the retail order. The
// first line is exclusion. Then a nebula has fog_far, zone_shell, shell_scalar, max_alpha and exclusion_tint. A field
// has exclude_billboards, exclude_dynamic_asteroids, empty_cube_frequency and billboard_count.
public static partial class VolumePlans
{
    /// <summary>The detail code of a hole of a nebula that is not a sphere.</summary>
    public const string NebulaHoleShape = "NebulaHoleShape";

    /// <summary>The detail code of a hole and an item in two systems.</summary>
    public const string OtherSystem = "OtherSystem";

    /// <summary>The detail code of a hole value of the other kind of item.</summary>
    public const string WrongKindValue = "WrongKindValue";

    /// <summary>The detail code of a hole without one place.</summary>
    public const string NeedsPlace = "NeedsPlace";

    /// <summary>The detail code of a hole edit of a file with owners in two systems.</summary>
    public const string SharedAcrossSystems = "SharedAcrossSystems";

    /// <summary>The detail code of a zone that is not a hole of the item.</summary>
    public const string NotAHole = "NotAHole";

    /// <summary>The detail code of a hole value that a request sets and removes.</summary>
    public const string SetAndClear = "SetAndClear";

    /// <summary>The detail code of a nav map color without the nebula look.</summary>
    public const string ColorNeedsNebula = "ColorNeedsNebula";

    /// <summary>The detail code of a wall value of a hole without a wall.</summary>
    public const string WallValueNeedsWall = "WallValueNeedsWall";

    /// <summary>The detail code of a hole zone that is the zone of an item that uses a file of the hole.</summary>
    public const string OwnZone = "OwnZone";

    /// <summary>The key that starts a new hole.</summary>
    private const string HoleStart = "exclusion";

    /// <summary>The key of the nav map color of a zone.</summary>
    private const string FogColorKey = HoleRule.FogColor;

    /// <summary>The values of a hole in the retail order of their lines, in the order of <see cref="HoleValue"/>. Each
    /// value has its name in a request, its key, and true for a value of a nebula.</summary>
    private static readonly (HoleValue Value, string Name, string Key, bool Nebula)[] HoleKeys =
    [
        (HoleValue.FogFar, "fog_far", "fog_far", true),
        (HoleValue.Wall, "wall", "zone_shell", true),
        (HoleValue.WallScale, "wall_scale", "shell_scalar", true),
        (HoleValue.WallOpacity, "wall_opacity", "max_alpha", true),
        (HoleValue.WallTint, "wall_tint", "exclusion_tint", true),
        (HoleValue.RemoveBillboards, "remove_billboards", "exclude_billboards", false),
        (HoleValue.RemoveDynamicAsteroids, "remove_dynamic_asteroids", "exclude_dynamic_asteroids", false),
        (HoleValue.EmptyCubes, "empty_cubes", "empty_cube_frequency", false),
        (HoleValue.BillboardCount, "billboard_count", "billboard_count", false),
    ];

    /// <summary>The name of a hole value in a request, for example <c>wall</c> for the wall model.</summary>
    internal static string NameOf(HoleValue value) => HoleKeys[(int)value].Name;

    /// <summary>True for a hole value of a nebula, false for a hole value of an asteroid field.</summary>
    internal static bool ForNebula(HoleValue value) => HoleKeys[(int)value].Nebula;

    /// <summary>The key of the line of a hole value, for example <c>zone_shell</c> for the wall model.</summary>
    internal static string KeyOf(HoleValue value) => HoleKeys[(int)value].Key;

    /// <summary>The name in a request of the hole value of a key, without letter case, for example <c>wall</c> for
    /// <c>zone_shell</c>. Null for a key that is not a hole value.</summary>
    internal static string? NameOfKey(string key) =>
        HoleKeys.FirstOrDefault(k => SceneSections.Is(k.Key, key)) is { Name: { } name } ? name : null;

    /// <summary>
    /// Plans a hole in one or more nebulae and asteroid fields of one system, as one entry of the edit history. The
    /// entry is "Cut hole &lt;zone&gt;". It makes the hole zone, or uses a zone of the system. Then it adds one hole
    /// that names the zone at the end of <c>[Exclusion Zones]</c> of each file of the items.
    /// </summary>
    /// <remarks>
    /// <para>A new zone gets the lines of the hole template of the rule data after its place, shape and size (see
    /// <see cref="HoleRule"/>). The template is the one of a nebula, of a field or of both, by the items that get the
    /// hole. A hole of a nebula copies the nav map color of the zone of the first nebula. The nickname is the first free
    /// <c>Zone_&lt;system&gt;_hole_&lt;n&gt;</c>.</para>
    /// <para>A zone of the system without a nav map look keeps its other bits. It gets the hole bit of each kind of
    /// item that gets the hole. A zone with a look keeps its bits, so the nav map still shows the look, and a note tells
    /// it. The zone of an item that uses a file of the hole refuses with <see cref="OwnZone"/>, because the hole then
    /// covers the whole item.</para>
    /// <para>An item whose file names the zone as a hole already does not change, and a note tells it. When no item
    /// changes, the plan changes nothing. Two items with one file give one hole. A change of a file that other items use
    /// asks first (see <see cref="AskWhenShared(EditSession, EditPlan, string, SectionRef?)"/>).</para>
    /// </remarks>
    /// <param name="volumes">The <c>[Nebula]</c> and <c>[Asteroids]</c> sections of one system.</param>
    /// <param name="values">The values of the new hole. A value of a nebula needs only nebulae, and a value of a field
    /// only fields. A wall value needs a wall (see <see cref="ExclusionHoles.LooseWallValues"/>).</param>
    public static VolumePlan CutHole(EditSession session, IReadOnlyList<SectionRef> volumes, HoleZone zone,
        HoleValues values)
    {
        var plan = new VolumePlan("Cut a hole");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (HoleTargets(session, plan, volumes) is not { } targets)
            return plan;
        var first = targets[0].Volume;
        foreach (var (value, _) in values.Given())
        {
            if (targets.FirstOrDefault(t => t.Nebula != HoleKeys[(int)value].Nebula) is { } other)
                return plan.Refuse(other.Volume.Path, $"{NameOf(value)} works only for {Article(!other.Nebula)}. Remove " +
                                                      $"it, or remove {Label(other.Volume)} from the request.",
                    other.Volume, WrongKindValue);
        }
        var valueTexts = values.Given().ToList();
        if (LooseWallKeys(valueTexts.Select(g => (KeyOf(g.Value), g.Text.Length > 0)).ToList()) is [_, ..] looseKeys)
        {
            var loose = looseKeys.Select(k => NameOf(ValueOf(k))).ToList();
            return plan.Refuse(first.Path, $"{NeedWall(loose)} in the hole. {LooseWallRetail(loose.Count)} Give wall, or " +
                                           $"remove {SceneSections.Join(loose)}.", detail: WallValueNeedsWall);
        }
        var places = (zone.Existing != null ? 1 : 0) + (zone.Around != null ? 1 : 0) + (zone.Position != null ? 1 : 0);
        var newMembers = zone.Shape != null || zone.Size != null || zone.Rotation != null || zone.Nickname != null;
        if (places != 1 || zone.Position != null && zone.Size == null || zone.Existing != null && newMembers)
            return plan.Refuse(first.Path, "Give one place for the hole: a zone alone, around with an optional size, or " +
                                           "a position and a size.", detail: NeedsPlace);

        // The place of the hole decides its system.
        string placePath, placeName;
        Vector3? center = zone.Position;
        if (zone.Existing is { } existing)
        {
            if (!SceneSections.Is(existing.Id.Type, SceneSections.ZoneType) || !session.IsSystemFile(existing.Path) ||
                session.Get(existing) == null || existing.Id.Key == null)
                return plan.Refuse(first.Path, $"The zone {Name(existing)} does not exist. Give a zone of the system, or " +
                                               "give the place of a new zone.", existing, MissionErrors.ItemNotFound);
            (placePath, placeName) = (existing.Path, $"the zone {existing.Id.Key}");
        }
        else if (zone.Around is { } around)
        {
            if (!SceneSections.Is(around.Id.Type, SceneSections.ObjectType) || !session.IsSystemFile(around.Path) ||
                session.Get(around) is not { } aroundView || SceneSections.Position(aroundView) is not { } position)
                return plan.Refuse(first.Path, $"{Name(around)} is not an object of a system with a position. Give an " +
                                               "object of the system.", around, MissionErrors.ItemNotFound);
            (placePath, placeName, center) = (around.Path, $"the object {around.Id.Key}", position);
        }
        else
            (placePath, placeName) = (first.Path, "the new zone");
        if (targets.FirstOrDefault(t => !VfsPath.Comparer.Equals(t.Volume.Path, placePath)) is { } elsewhere)
            return plan.Refuse(elsewhere.Volume.Path, $"{Cap(Label(elsewhere.Volume))} is in the system " +
                                                      $"{SystemName(session, elsewhere.Volume.Path)}, but {placeName} is " +
                                                      $"in {SystemName(session, placePath)}. A hole and its item must be " +
                                                      "in one system.", elsewhere.Volume, OtherSystem);
        // A hole in the zone of an item covers the whole item. No retail file names the zone of one of its users.
        if (zone.Existing is { Id.Key: { } holeZone } &&
            targets.SelectMany(t => session.FieldFiles.UsersOf(t.File)).FirstOrDefault(u =>
                VfsPath.Comparer.Equals(u.Path, placePath) && SceneSections.Is(u.Id.Key ?? "", holeZone)) is { } zoneOwner)
            return plan.Refuse(placePath, $"The zone {holeZone} is the zone of {Label(zoneOwner)}. A hole in the zone " +
                                          "of its item covers the whole item. Give another zone, around or a position " +
                                          "and a size.", zone.Existing, OwnZone);
        var system = session.SystemNicknameOf(placePath) ?? SceneSections.FileName(placePath);
        var binary = session.IsBinaryFile(placePath);

        string zoneName;
        if (zone.Existing is { Id.Key: { } existingName })
            zoneName = existingName;
        else if (ZoneNickname(session, $"Zone_{system}_hole", zone.Nickname, binary, out var nameRefusal) is { } name)
            zoneName = name;
        else
            return plan.Refuse(placePath, nameRefusal!.Message, nameRefusal.Target, nameRefusal.Detail);
        plan.Label = $"Cut hole {zoneName}";

        // The items whose file names the zone as a hole already do not change.
        var notes = new List<string>();
        var changed = new List<HoleTarget>();
        foreach (var target in targets)
        {
            if (IsHoleOf(session, target.File, zoneName))
                notes.Add($"The zone {zoneName} is a hole of {Label(target.Volume)} already. The edit did not change " +
                          $"{Label(target.Volume)}. Use scene_set_hole to change the hole.");
            else
                changed.Add(target);
        }
        var files = changed.Select(t => t.File).Distinct(VfsPath.Comparer).ToList();
        foreach (var file in files)
        {
            if (FileProblem(session, file) is { } problem)
                return plan.Refuse(file, problem.Message, detail: problem.Detail);
        }
        var nebula = (changed.Count > 0 ? changed : targets).Any(t => t.Nebula);
        var field = (changed.Count > 0 ? changed : targets).Any(t => !t.Nebula);

        var commands = new List<EditCommand>();
        var adds = new List<SectionRef>();
        var changes = new List<SectionRef>();
        var warnings = new List<Diagnostic>();
        SectionRef zoneRef;
        if (zone.Existing is { } used)
        {
            zoneRef = used;
            var shape = ZoneShapes.Read(session, used)?.Shape ?? UniverseSchema.ZoneShape.SPHERE;
            if (shape != UniverseSchema.ZoneShape.SPHERE && changed.Any(t => t.Nebula))
                return plan.Refuse(placePath, $"The zone {zoneName} is {SceneSections.WithArticle(ShapeWord(shape))}. " +
                                              NebulaSphere, used, NebulaHoleShape);
            if (changed.Count > 0)
            {
                var view = session.Get(used)!;
                var flags = Flags(view.Lines(FlagsKey).LastOrDefault()?.Values);
                var bits = (nebula ? MapLook.NebulaHole : 0) | (field ? MapLook.FieldHole : 0);
                if (MapLook.HasLook(flags) && !MapLook.IsHole(flags))
                    notes.Add($"The zone {zoneName} keeps its nav map look {MapLook.Of(flags)}, so the nav map does not " +
                              "show the hole in black. Use scene_set_map_look with the look hole to show it in black.");
                else if ((flags | bits) != flags)
                {
                    if (view.ReadOnlyReason is { } reason)
                        return plan.Refuse(placePath, $"{zoneName}: {reason}", used);
                    commands.Add(EditCommand.SetLinesFromText(used, FlagsKey,
                        [(flags | bits).ToString(CultureInfo.InvariantCulture)]));
                    changes.Add(used);
                }
            }
        }
        else
        {
            var shape = zone.Shape ?? UniverseSchema.ZoneShape.SPHERE;
            if (shape != UniverseSchema.ZoneShape.SPHERE && nebula)
                return plan.Refuse(placePath, NebulaSphere, detail: NebulaHoleShape);
            if (session.Lists.RuleData.Builders.Holes is not { } rule)
                return plan.Refuse(placePath, "The rule data has no rules for a new hole.");
            if (zone.Size is { } given && SizeProblem(shape, given) is { } sizeProblem)
                return plan.Refuse(placePath, sizeProblem, detail: MissionErrors.FieldValue);
            var size = zone.Size ?? (shape == UniverseSchema.ZoneShape.SPHERE
                ? [rule.Around]
                : ZoneShapes.SizeFor(shape, new Vector3(2 * rule.Around)));
            SectionView? nebulaZone = null;
            if (targets.FirstOrDefault(t => t.Nebula) is { } owner && ScenePlans.ZoneOf(session, owner.Volume) is { } of)
                nebulaZone = session.Get(of);
            if (HoleZoneEntries(rule.For(nebula, field), zoneName, center!.Value, shape, size, zone.Rotation, nebulaZone,
                    binary, out var lineError) is not { } entries)
                return plan.Refuse(placePath, lineError!);
            commands.Add(EditCommand.AddSection(placePath, SceneSections.ZoneType, entries));
            zoneRef = new SectionRef(placePath, new SectionIdentity(SceneSections.ZoneType, zoneName));
            adds.Add(zoneRef);
            warnings.AddRange(ScenePlans.DanglingWarnings(session, zoneName, placePath));
        }

        foreach (var file in files)
        {
            var kind = changed.First(t => VfsPath.Comparer.Equals(t.File, file)).Nebula;
            var runLines = new List<(string Name, string Text)> { (HoleStart, zoneName) };
            runLines.AddRange(valueTexts.Where(g => HoleKeys[(int)g.Value].Nebula == kind)
                .Select(g => (KeyOf(g.Value), g.Text)));
            if (ScenePlans.Entries(runLines, session.IsBinaryFile(file), out var lineError) is not { } run)
                return plan.Refuse(file, lineError!);
            commands.Add(HoleSection(session, file) is { } section
                ? LinesCommand(section, SectionRuns.Lines(session.WorkingSection(section)!), lines =>
                    ExclusionHoles.Append(lines, run), plan.Label)!
                : EditCommand.AddSection(file, ExclusionHoles.SectionType, run));
        }

        AskWhenShared(session, plan, files, changed.Select(t => t.Volume).ToList());
        changes.AddRange(changed.Select(t => t.Volume)
            .Concat(files.SelectMany(f => session.FieldFiles.UsersOf(f)))
            .Distinct());
        plan.Zone = zoneRef;
        plan.ChangedFiles = files;
        plan.Adds = adds;
        plan.Changes = changes;
        plan.Warnings = warnings;
        plan.Notes = notes;
        plan.SelectAfter = zoneRef;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Plans a change of the values of a hole of a nebula or an asteroid field, as one entry of the edit history. The
    /// entry is "Set hole &lt;zone&gt;". A value of the request replaces the line of the value, and a value in
    /// <paramref name="clear"/> removes it. A new line goes to its retail place in the hole. The other lines stay.
    /// </summary>
    /// <remarks>A file can name a zone in more than one hole, and each such hole gets the change. A wall value of the
    /// request needs a wall in each hole. A clear of the wall also needs a clear of each wall value of a hole (see
    /// <see cref="ExclusionHoles.LooseWallValues"/>). A change of a file that other items use asks first. Without a
    /// change, the plan changes nothing.</remarks>
    /// <param name="volume">The <c>[Nebula]</c> or <c>[Asteroids]</c> section.</param>
    /// <param name="zone">The zone of the hole.</param>
    /// <param name="clear">The values to remove, or null. The game then uses its default.</param>
    public static VolumePlan SetHole(EditSession session, SectionRef volume, SectionRef zone, HoleValues values,
        IReadOnlyCollection<HoleValue>? clear = null) =>
        ChangeHole(session, volume, zone, values, clear ?? []);

    /// <summary>
    /// Plans the remove of a hole of a nebula or an asteroid field, as one entry of the edit history. The entry is
    /// "Remove hole &lt;zone&gt;". The hole goes from the file, and the zone stays, as Unity keeps the GameObject when
    /// a component goes. A zone with a hole bit keeps it. A note tells it when no other file of the system names the
    /// zone as a hole.
    /// </summary>
    /// <remarks>A file can name a zone in more than one hole, and each such hole goes. A change of a file that other
    /// items use asks first.</remarks>
    /// <param name="volume">The <c>[Nebula]</c> or <c>[Asteroids]</c> section.</param>
    /// <param name="zone">The zone of the hole.</param>
    public static VolumePlan RemoveHole(EditSession session, SectionRef volume, SectionRef zone) =>
        ChangeHole(session, volume, zone, null, []);

    /// <summary>
    /// Plans the nav map look of a zone, as one entry of the edit history. The zone can also be the zone of a nebula or
    /// of an asteroid field. The entry is "Set the map look of &lt;zone&gt;". A look of <see cref="MapLook.AllNames"/>
    /// replaces the look bits of <c>property_flags</c>, and the other bits stay. A color sets
    /// <c>property_fog_color</c>, which only the nebula look uses.
    /// </summary>
    /// <remarks>The look <see cref="MapLook.Hole"/> sets the hole bits of the holes that name the zone. These holes are
    /// in the files of the nebulae and the fields of the system. A nebula hole gives its bit, and a field hole gives its
    /// bit. A zone that no hole names gets both bits, as the hole zones of the Li01 stations have them. Each other look
    /// removes both hole bits, because the nav map draws a zone with a hole bit black. The plan changes only the system
    /// file, so it does not ask.</remarks>
    /// <param name="target">A <c>[zone]</c>, <c>[Nebula]</c> or <c>[Asteroids]</c> section of a system file.</param>
    /// <param name="look">A name of <see cref="MapLook.AllNames"/>, without letter case, or null to keep the look.</param>
    /// <param name="color">The nav map color from 0 to 255 for red, green and blue, or null to keep it.</param>
    public static VolumePlan SetMapLook(EditSession session, SectionRef target, string? look, Vector3? color)
    {
        var plan = new VolumePlan("Set the map look");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        SectionRef zone;
        if (SceneSections.IsVolume(session, target) && session.Get(target) != null)
        {
            if (ScenePlans.ZoneOf(session, target) is not { } volumeZone)
                return plan.Refuse(target.Path, $"{Cap(Label(target))} has no zone in its system file.", target,
                    MissionErrors.ItemNotFound);
            zone = volumeZone;
        }
        else if (SceneSections.Is(target.Id.Type, SceneSections.ZoneType) && session.IsSystemFile(target.Path) &&
                 session.Get(target) != null && target.Id.Key != null)
            zone = target;
        else
            return plan.Refuse(target.Path, $"{Name(target)} is not a zone, a nebula or an asteroid field. Give one of " +
                                            "them.", target, NotAVolume);
        if (look == null && color == null)
            return plan.Refuse(target.Path, "Give a look, a color or both.", target, MissionErrors.ValueMissing);
        var view = session.Get(zone)!;
        var zoneName = zone.Id.Key!;
        plan.Label = $"Set the map look of {zoneName}";
        if (view.ReadOnlyReason is { } reason)
            return plan.Refuse(zone.Path, $"{zoneName}: {reason}", zone);

        var flags = Flags(view.Lines(FlagsKey).LastOrDefault()?.Values);
        var changed = flags;
        if (look != null)
        {
            try
            {
                changed = MapLook.Set(flags, look.Trim(), HoleBitsOf(session, zone.Path, zoneName));
            }
            catch (ArgumentException e)
            {
                return plan.Refuse(zone.Path, ErrorText.Of(e), zone, MissionErrors.FieldValue);
            }
        }
        if (color != null && MapLook.Of(changed) != MapLook.Nebula)
            return plan.Refuse(zone.Path, "Only the nebula look uses a color. Set look to nebula, or remove color.", zone,
                ColorNeedsNebula);

        var commands = new List<EditCommand>();
        if (changed != flags)
            commands.Add(changed == 0
                ? EditCommand.RemoveName(zone, FlagsKey)
                : EditCommand.SetLinesFromText(zone, FlagsKey, [changed.ToString(CultureInfo.InvariantCulture)]));
        if (color is { } c && (Numbers(view.Lines(FogColorKey).LastOrDefault()?.Values) is not [var r, var g, var b] ||
                                 (r, g, b) != (c.X, c.Y, c.Z)))
            commands.Add(EditCommand.SetLinesFromText(zone, FogColorKey, [ScenePlans.NumbersText([c.X, c.Y, c.Z])]));
        plan.Zone = zone;
        plan.Changes = commands.Count > 0 ? [zone] : [];
        plan.SelectAfter = zone;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>A nebula or an asteroid field of a hole request, with the install path of its file.</summary>
    private sealed record HoleTarget(SectionRef Volume, bool Nebula, string File);

    /// <summary>The text of the refusal of a hole of a nebula that is not a sphere.</summary>
    private const string NebulaSphere =
        "A hole of a nebula must be a sphere. The retail games log a data error for another shape.";

    /// <summary>The items of a hole request with their files, without a repeated item, or null when the plan refuses.
    /// Each item is a <c>[Nebula]</c> or an <c>[Asteroids]</c> section whose file exists.</summary>
    private static List<HoleTarget>? HoleTargets(EditSession session, VolumePlan plan, IReadOnlyList<SectionRef> volumes)
    {
        if (volumes.Count == 0)
        {
            plan.Refuse("", "Give one or more nebulae or asteroid fields.", detail: NotAVolume);
            return null;
        }
        var targets = new List<HoleTarget>();
        foreach (var volume in volumes.Distinct())
        {
            if (TargetOf(session, plan, volume) is not { } target)
                return null;
            targets.Add(target);
        }
        return targets;
    }

    /// <summary>A nebula or an asteroid field with its file, or null when the plan refuses it.</summary>
    private static HoleTarget? TargetOf(EditSession session, VolumePlan plan, SectionRef volume)
    {
        if (session.Get(volume) is not { } view || !SceneSections.IsVolume(session, volume))
        {
            plan.Refuse(volume.Path, $"{Name(volume)} is not a nebula or an asteroid field. Give the [Nebula] or the " +
                                     "[Asteroids] section of a system.", volume, NotAVolume);
            return null;
        }
        if (FileOf(session, view) is not var (path, _))
        {
            plan.Refuse(volume.Path, $"{Cap(Label(volume))} names no file that exists, so it has no file for a hole.",
                volume, TemplateIncomplete);
            return null;
        }
        return new HoleTarget(volume, VolumeChecks.KindOf(volume.Id.Type) == true, path);
    }

    /// <summary>
    /// Plans a change or the remove of each hole of a zone in the file of an item (see <see cref="SetHole"/> and
    /// <see cref="RemoveHole"/>).
    /// </summary>
    /// <param name="values">The new values, or null to remove the holes.</param>
    private static VolumePlan ChangeHole(EditSession session, SectionRef volume, SectionRef zone, HoleValues? values,
        IReadOnlyCollection<HoleValue> clear)
    {
        var remove = values == null;
        var zoneName = zone.Id.Key ?? Name(zone);
        var plan = new VolumePlan(remove ? $"Remove hole {zoneName}" : $"Set hole {zoneName}");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (TargetOf(session, plan, volume) is not { } target)
            return plan;
        var label = Label(volume);
        if (FileProblem(session, target.File) is { } problem)
            return plan.Refuse(target.File, problem.Message, volume, problem.Detail);
        var sections = session.Sections(target.File)
            .Where(s => SceneSections.Is(s.Id.Type, ExclusionHoles.SectionType) &&
                        ExclusionHoles.Runs(session.WorkingSection(s)!, zoneName).Count > 0)
            .ToList();
        if (!SceneSections.Is(zone.Id.Type, SceneSections.ZoneType) || sections.Count == 0)
            return plan.Refuse(target.File, $"The zone {zoneName} is not a hole of {label}. Use scene_cut_hole to make " +
                                            "it a hole.", volume, NotAHole);
        var given = (values ?? HoleValues.None).Given().ToList();
        if (given.Select(g => g.Value).Where(clear.Contains).ToList() is [var both, ..])
            return plan.Refuse(target.File, $"{NameOf(both)} is in clear and has a value. Give one of them.", volume,
                SetAndClear);
        if (given.Select(g => g.Value).Concat(clear).Where(v => HoleKeys[(int)v].Nebula != target.Nebula).ToList() is
            [var wrong, ..])
            return plan.Refuse(target.File, $"{NameOf(wrong)} works only for {Article(!target.Nebula)}. Remove " +
                                            $"{NameOf(wrong)}.", volume, WrongKindValue);
        if (ScenePlans.Entries(given.Select(g => (KeyOf(g.Value), g.Text)), session.IsBinaryFile(target.File),
                out var lineError) is not { } entries)
            return plan.Refuse(target.File, lineError!, volume);
        var cleared = clear.Select(KeyOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var givenKeys = given.Select(g => KeyOf(g.Value)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The wall values without a wall after the change. These are the values of the request, and the old values of
        // a hole whose wall the change removes. An old value that had no wall before the change stays as it was, and
        // the save checks warn about it.
        var looseGiven = new SortedSet<HoleValue>();
        var looseKept = new SortedSet<HoleValue>();
        var holes = 0;
        List<EntryView> Change(IReadOnlyList<Entry> hole)
        {
            holes++;
            if (remove)
                return [];
            var before = LooseWallKeys(hole.Select(l => (l.Name, HasValue(l.ToArray()))).ToList());
            var changed = Changed(hole, entries, cleared);
            foreach (var key in LooseWallKeys(changed.Select(l => (l.Name, HasValue(l.Values))).ToList()))
            {
                if (givenKeys.Contains(key))
                    looseGiven.Add(ValueOf(key));
                else if (!before.Contains(key, StringComparer.OrdinalIgnoreCase))
                    looseKept.Add(ValueOf(key));
            }
            return changed;
        }
        var commands = new List<EditCommand>();
        foreach (var section in sections)
        {
            if (session.Get(section)?.ReadOnlyReason is { } reason)
                return plan.Refuse(target.File, $"{SceneSections.FileName(target.File)}: {reason}", volume);
            var command = LinesCommand(section, SectionRuns.Lines(session.WorkingSection(section)!), lines =>
                ExclusionHoles.Replace(lines, zoneName, Change), plan.Label);
            if (command != null)
                commands.Add(command);
        }
        var holeText = $"{(holes > 1 ? "a" : "the")} hole {zoneName} of {label}";
        var wallCleared = clear.Contains(HoleValue.Wall);
        if (looseGiven.Select(NameOf).ToList() is [_, ..] givenNames)
            return plan.Refuse(target.File, $"{NeedWall(givenNames)}, and {holeText} has no wall. " +
                                            $"{LooseWallRetail(givenNames.Count)} " +
                                            (wallCleared ? "Remove wall from clear" : "Give wall") +
                                            $", or remove {SceneSections.Join(givenNames)}.", volume, WallValueNeedsWall);
        // As Unity refuses to remove a component that another component requires, a clear keeps a needed wall.
        if (looseKept.Select(NameOf).ToList() is [_, ..] keptNames)
            return plan.Refuse(target.File, $"{NeedWall(keptNames)}, and the change removes the wall of {holeText}. " +
                                            $"{LooseWallRetail(keptNames.Count)} Add {SceneSections.Join(keptNames)} to " +
                                            "clear, or keep the wall.", volume, WallValueNeedsWall);
        // The note waits for the last hole of the zone, as the note of a delete waits for the last item of a zone.
        // While another file of the system names the zone as a hole, the hole look stays right.
        if (remove && commands.Count > 0 && session.Get(zone) is { } zoneView &&
            MapLook.IsHole(Flags(zoneView.Lines(FlagsKey).LastOrDefault()?.Values)) &&
            !IsHoleOfOtherFile(session, volume.Path, zoneName, target.File))
            plan.Notes = [$"The zone {zoneName} keeps the hole look on the nav map. Use scene_set_map_look to change it."];

        if (commands.Count > 0)
        {
            AskWhenShared(session, plan, [target.File], [volume]);
            plan.Changes = [volume, .. session.FieldFiles.UsersOf(target.File).Where(u => !u.Equals(volume))];
            plan.ChangedFiles = [target.File];
        }
        plan.Volume = volume;
        plan.Zone = zone;
        plan.File = target.File;
        plan.SelectAfter = volume;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// The lines of a hole with new values. The line of each value of <paramref name="entries"/> takes the place of its
    /// old line, and the lines of <paramref name="cleared"/> go. A value without an old line goes after the last line
    /// that comes before it in the retail order. The other lines stay.
    /// </summary>
    private static List<EntryView> Changed(IReadOnlyList<Entry> hole, IReadOnlyList<EntryView> entries,
        IReadOnlySet<string> cleared)
    {
        var result = new List<EntryView>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in hole)
        {
            if (cleared.Contains(line.Name))
                continue;
            if (entries.FirstOrDefault(e => SceneSections.Is(e.Name, line.Name)) is { } entry)
            {
                if (placed.Add(entry.Name))
                    result.Add(entry);
                continue;
            }
            result.Add(new EntryView(line.Name, line.ToArray()));
        }
        foreach (var entry in entries.Where(e => !placed.Contains(e.Name)))
        {
            var rank = Rank(entry.Name);
            var at = result.FindLastIndex(l => Rank(l.Name) < rank) + 1;
            result.Insert(at, entry);
        }
        return result;
    }

    /// <summary>The place of a key in the retail order of the lines of a hole. It is -1 for the start line, the index of
    /// a value, or the end for another key.</summary>
    private static int Rank(string key) =>
        ExclusionHoles.IsStart(key) ? -1
        : Array.FindIndex(HoleKeys, k => SceneSections.Is(k.Key, key)) is >= 0 and var at ? at
        : int.MaxValue;

    /// <summary>The hole value of the key of a line of a hole.</summary>
    private static HoleValue ValueOf(string key) =>
        HoleKeys.First(k => SceneSections.Is(k.Key, key)).Value;

    /// <summary>True when the values of a line start with a value that is not empty.</summary>
    private static bool HasValue(IReadOnlyList<ValueBase> values) =>
        values.Count > 0 && values[0].ToString()?.Trim() is { Length: > 0 };

    /// <summary>The keys of the wall values of the lines of a hole without a wall before them (see
    /// <see cref="ExclusionHoles.LooseWallValues"/>), in their order.</summary>
    private static List<string> LooseWallKeys(IReadOnlyList<(string Key, bool HasValue)> hole) =>
        ExclusionHoles.LooseWallValues(hole).Select(i => hole[i].Key).ToList();

    /// <summary>The start of the refusal of wall values without a wall, for example "wall_scale needs a wall".</summary>
    private static string NeedWall(IReadOnlyList<string> names) =>
        $"{SceneSections.Join(names)} {(names.Count == 1 ? "needs" : "need")} a wall";

    /// <summary>What the retail games do with wall values without a wall in their hole.</summary>
    private static string LooseWallRetail(int count) => count == 1
        ? "Without a wall, the retail games give the value to the wall of an earlier hole in the file, or ignore it."
        : "Without a wall, the retail games give the values to the wall of an earlier hole in the file, or ignore them.";

    /// <summary>
    /// The command that sets the lines of a section to the lines that <paramref name="change"/> gives for its lines, or
    /// null when the lines do not change.
    /// </summary>
    private static EditCommand? LinesCommand(SectionRef section, IReadOnlyList<Entry> lines,
        Func<IReadOnlyList<Entry>, List<EntryView>> change, string label)
    {
        var changed = change(lines);
        if (changed.Count == lines.Count && changed.Zip(lines).All(p => SameLine(p.First, p.Second)))
            return null;
        var names = lines.Select(l => l.Name).Concat(changed.Select(l => l.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return EditCommand.SetLineBlock(section, names, changed, label);
    }

    /// <summary>True when a new line has the key and the values of an old line.</summary>
    private static bool SameLine(EntryView line, Entry old) =>
        line.Name.Equals(old.Name, StringComparison.Ordinal) && line.Values.Count == old.Count &&
        line.Values.Zip(old).All(p => p.First.ToString() == p.Second.ToString());

    /// <summary>The first <c>[Exclusion Zones]</c> section of a file in W, or null.</summary>
    private static SectionRef? HoleSection(EditSession session, string file) =>
        session.Sections(file).FirstOrDefault(s => SceneSections.Is(s.Id.Type, ExclusionHoles.SectionType));

    /// <summary>True when a hole of a file in W names a zone.</summary>
    private static bool IsHoleOf(EditSession session, string file, string zone) =>
        session.WorkingSections(file) is { } sections &&
        sections.Any(s => SceneSections.Is(s.Name, ExclusionHoles.SectionType) && ExclusionHoles.Runs(s, zone).Count > 0);

    /// <summary>True when the file of a nebula or an asteroid field of a system names a zone as a hole in W. Only a file
    /// other than <paramref name="file"/> counts.</summary>
    /// <param name="system">The install path of the system file.</param>
    private static bool IsHoleOfOtherFile(EditSession session, string system, string zone, string file) =>
        session.Sections(system).Any(volume =>
            VolumeChecks.KindOf(volume.Id.Type) != null && session.Get(volume) is { } view &&
            FileOf(session, view) is var (path, _) && !VfsPath.Comparer.Equals(path, file) && IsHoleOf(session, path, zone));

    /// <summary>
    /// Why a hole edit cannot change a file, or null. The file is read-only, or it has owners in two systems. A hole
    /// names a zone of one system, so a hole edit of such a file refuses.
    /// </summary>
    private static Refusal? FileProblem(EditSession session, string file) =>
        ReadOnlyFile(session, file) ?? OtherSystems(session, file, "A hole");

    /// <summary>Why a plan cannot change a nebula file or an asteroid field file because the file is read-only, or
    /// null.</summary>
    private static Refusal? ReadOnlyFile(EditSession session, string file) =>
        session.OpenDocument(file)?.ReadOnlyReason is { } reason
            ? new Refusal($"{SceneSections.FileName(file)}: {reason}")
            : null;

    /// <summary>Why a plan cannot name a zone in a file with owners in two systems, or null. A zone of a hole or of a
    /// loot section is a zone of one system.</summary>
    /// <param name="what">What names the zone, for example "A hole".</param>
    private static Refusal? OtherSystems(EditSession session, string file, string what)
    {
        var owners = session.FieldFiles.OwnersOf(file);
        return owners.Count > 1
            ? new Refusal($"The file {VfsPath.Normalize(file) ?? file} has owners in the systems " +
                          $"{SceneSections.Join(owners.Select(o => SystemName(session, o)))}. {what} names a zone of one " +
                          "system. Call scene_make_volume_unique first.", SharedAcrossSystems)
            : null;
    }

    /// <summary>
    /// The lines of a new hole zone: the nickname, the place, the shape and the size, then the lines of the template.
    /// The line <see cref="HoleRule.FogColor"/> without a value copies the nav map color of the zone of the nebula, and
    /// goes when that zone has none. Null with the error when the file cannot hold a line.
    /// </summary>
    /// <param name="nebulaZone">The zone of the nebula of the hole, or null.</param>
    private static List<EntryView>? HoleZoneEntries(HoleTemplate template, string nickname, Vector3 center,
        UniverseSchema.ZoneShape shape, IReadOnlyList<float> size, Vector3? rotation, SectionView? nebulaZone, bool binary,
        out string? error)
    {
        if (ScenePlans.Entries(ScenePlans.ZoneLines(nickname, center, shape, size, rotation), binary, out error) is not
            { } entries)
            return null;
        foreach (var line in template.Lines)
        {
            if (line.Value == null)
            {
                if (nebulaZone?.Lines(line.Key).LastOrDefault() is { } copied)
                    entries.Add(new EntryView(line.Key, copied.Values.Select(v => SectionCopies.Stored(v, binary)).ToList()));
                continue;
            }
            if (ScenePlans.Entries([(line.Key, line.Value)], binary, out error) is not { } one)
                return null;
            entries.AddRange(one);
        }
        return entries;
    }

    /// <summary>
    /// The hole bits of the holes that name a zone in the files of the nebulae and the asteroid fields of its system. A
    /// nebula hole gives its bit, and a field hole gives its bit. Both bits when no hole names the zone.
    /// </summary>
    private static int HoleBitsOf(EditSession session, string system, string zone)
    {
        var bits = 0;
        foreach (var volume in session.Sections(system).Where(s => VolumeChecks.KindOf(s.Id.Type) != null))
        {
            if (session.Get(volume) is { } view && FileOf(session, view) is var (path, _) && IsHoleOf(session, path, zone))
                bits |= VolumeChecks.KindOf(volume.Id.Type) == true ? MapLook.NebulaHole : MapLook.FieldHole;
        }
        return bits == 0 ? MapLook.HoleBits : bits;
    }

    /// <summary>The nickname of the system of a system file for a message, or the name of the file.</summary>
    private static string SystemName(EditSession session, string path) =>
        session.SystemNicknameOf(path) ?? SceneSections.FileName(path);
}
