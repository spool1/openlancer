using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Strings;

namespace OpenLancer.Data.Editing.Scene;

// The plans of the sections of a nebula file or an asteroid field file, of the asteroids and of the mining loot (content
// phase C7). A new section goes to its retail place in a whole file of the active mod. In a patch, it goes at the end of
// the file, and each section that the retail games must read after it moves after it.
public static partial class VolumePlans
{
    /// <summary>The detail code of a remove of the fog of a nebula.</summary>
    public const string FogRequired = "FogRequired";

    /// <summary>The detail code of a remove of <c>[Field]</c> while cube asteroids or far asteroids need it.</summary>
    public const string FieldRequired = "FieldRequired";

    /// <summary>The detail code of a remove of <c>[TexturePanels]</c> while sections name shapes.</summary>
    public const string PanelsRequired = "PanelsRequired";

    /// <summary>The detail code of a key that the section does not have.</summary>
    public const string KeyUnknown = "KeyUnknown";

    /// <summary>The detail code of a key that a request gives as rows, not as a value.</summary>
    public const string UseRows = "UseRows";

    /// <summary>The detail code of an index of a section that the file does not have.</summary>
    public const string NoSuchIndex = "NoSuchIndex";

    /// <summary>The detail code of a section of the other kind of file.</summary>
    public const string SectionOfOtherKind = "SectionOfOtherKind";

    /// <summary>The detail code of a change of one of two sections of a type in a patch.</summary>
    public const string NotPatchable = "NotPatchable";

    /// <summary>The detail code of more shapes than the retail games keep.</summary>
    public const string ShapesLimit = "Shapes";

    /// <summary>The detail code of two loot rows for the whole field.</summary>
    public const string TwoFieldRows = "TwoFieldRows";

    /// <summary>The key of the value of a fog color and of a cube asteroid.</summary>
    private const string ColorKey = "color";

    /// <summary>The key of a cube asteroid and of a moving asteroid.</summary>
    private const string AsteroidKey = "asteroid";

    /// <summary>The key of the zone of a loot section.</summary>
    private const string ZoneKey = "zone";

    /// <summary>The note of each loot plan.</summary>
    private const string NoLootInPlay = "OpenLancer Play drops no loot from asteroids yet. Check the loot in a retail game.";

    /// <summary>The warning of the asteroid plan and of the loot plan for loot without moving asteroids. It names the
    /// agent tool, where the save check names the section.</summary>
    internal const string LootWithoutMovingRows =
        $"{VolumeChecks.LootWithoutRocksStart} Add moving asteroids with the dynamic rows of " +
        "scene_set_field_asteroids.";

    /// <summary>The note of a set of the lightning bolts. With a gap above 0, the retail games start the first bolt
    /// after a countdown that never ends.</summary>
    private const string NoBoltsShown =
        "With a gap above 0, the retail games show no lightning bolt. OpenLancer Play does not read [Lightning].";

    /// <summary>The ids of the sections that <see cref="SetSection"/> changes. The holes, the moving asteroids and the
    /// mining loot have plans of their own. OpenLancer Play does not read the band of a hole, and no game reads the
    /// properties, so <c>set_fields</c> changes them.</summary>
    private static readonly HashSet<string> SetIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "texture_panels", "fog", "exterior", "nebula_light", "clouds", "background_lightning", "dynamic_lightning",
        "lightning", "field", "cube_rotation", "band", "asteroid_billboards",
    };

    /// <summary>The keys of a moving asteroid in the retail order of their lines.</summary>
    private static readonly string[] MovingKeys =
    [
        AsteroidKey, "count", "placement_radius", "placement_offset", "max_velocity", "max_angular_velocity",
        "color_shift",
    ];

    /// <summary>The keys of the mining loot that a loot plan writes, in the retail order of their lines.</summary>
    private static readonly string[] LootKeys =
        ["dynamic_loot_container", "dynamic_loot_commodity", "dynamic_loot_count", "dynamic_loot_difficulty"];

    /// <summary>The ids of the sections of a kind of file that <see cref="SetSection"/> changes, in the retail
    /// order.</summary>
    public static IReadOnlyList<string> SectionIds(VolumeKind kind) =>
        VolumeSections.Of(kind == VolumeKind.Nebula).Select(s => s.Id).Where(SetIds.Contains).ToList();

    /// <summary>
    /// Plans a change of one section of the file of a nebula or an asteroid field, as one entry of the edit history. The
    /// entry is "Set [&lt;section&gt;] of &lt;item&gt;" or "Remove [&lt;section&gt;] of &lt;item&gt;". A set changes the
    /// keys of the request and adds the section when the file does not have it. A remove removes the section.
    /// </summary>
    /// <remarks>
    /// <para>A new section gets each key that OpenLancer Play needs, unless the request gives the key (see
    /// <see cref="VolumeKey.NewValue"/>). So does a section that gets the line that makes a key necessary, for example
    /// the first shape of the outer cloud. <see cref="VolumePlan.DefaultsWritten"/> names these keys.</para>
    /// <para>In a whole file of the active mod, a new section goes to its retail place. In a patch, it goes at the end
    /// of the file. Then each section that the retail games must read after it moves after it, as a delete and a new
    /// section. A section before <c>[TexturePanels]</c> that gets its first shape also moves after the panels. A fix of
    /// the plan tells each move.</para>
    /// <para>A remove keeps a section that the file needs, as Unity keeps a component that another component requires.
    /// These sections are the fog of a nebula, <c>[Field]</c> while cube asteroids or far asteroids need it, and
    /// <c>[TexturePanels]</c> while sections name shapes.</para>
    /// <para>A new fog color also sets the nav map color of the zone of the item, unless
    /// <see cref="VolumeSectionEdit.MapColor"/> is false. A change of a file that other items use asks first (see
    /// <see cref="AskWhenShared(EditSession, EditPlan, string, SectionRef?)"/>). Without a change, the plan changes
    /// nothing.</para>
    /// </remarks>
    /// <param name="volume">The <c>[Nebula]</c> or <c>[Asteroids]</c> section.</param>
    public static VolumePlan SetSection(EditSession session, SectionRef volume, VolumeSectionEdit edit)
    {
        var plan = new VolumePlan("Set a section");
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (TargetOf(session, plan, volume) is not { } target)
            return plan;
        var (nebula, file, label) = (target.Nebula, target.File, Label(volume));
        if (EditedSection(nebula, edit.Section, label, out var refusal) is not { } info)
            return plan.Refuse(file, refusal!.Message, volume, refusal.Detail);
        var type = info.Type;
        plan.Label = edit.Remove ? $"Remove [{type}] of {label}" : $"Set [{type}] of {label}";
        if (ReadOnlyFile(session, file) is { } readOnly)
            return plan.Refuse(file, readOnly.Message, volume, readOnly.Detail);
        var all = session.Sections(file);
        var sections = session.WorkingSections(file)!;
        var refs = all.Where(s => SceneSections.Is(s.Id.Type, type)).ToList();
        if (edit.Index < 0 || edit.Index > 0 && edit.Index >= refs.Count)
            return plan.Refuse(file, refs.Count == 0
                ? $"The file {file} has no [{type}] section. Give the index 0."
                : $"The file {file} has {Plural.Count(refs.Count, $"[{type}] section")}. Give an index from 0 to " +
                  $"{refs.Count - 1}.", volume, NoSuchIndex);
        var whole = session.OpenDocument(file)?.IsWholeFile == true;
        if (!whole && refs.Count > 1)
            return plan.Refuse(file, $"The file {file} has {Plural.Count(refs.Count, $"[{type}] section")}, so a patch " +
                                     "cannot change one. Call scene_make_volume_unique first.", volume, NotPatchable);
        if (edit.Remove && (edit.Values.Count > 0 || edit.Shapes != null || edit.Files != null))
            return plan.Refuse(file, "A remove takes no values, shapes or files. Remove the section alone, or set its " +
                                     "keys.", volume, MissionErrors.ValueKind);
        var binary = session.IsBinaryFile(file);
        if (RequestLines(info, edit, binary, out refusal) is not { } wanted)
            return plan.Refuse(file, refusal!.Message, volume, refusal.Detail);

        var commands = new List<EditCommand>();
        var defaults = new List<string>();
        var fixes = new List<PlannedFix>();
        var notes = new List<string>();
        if (refs.Count > edit.Index)
        {
            var section = refs[edit.Index];
            var view = session.Get(section)!;
            if (view.ReadOnlyReason is { } reason)
                return plan.Refuse(file, $"{section.Id}: {reason}", volume);
            if (edit.Remove)
            {
                var index = IndexOf(all, section);
                var remaining = sections.Where((_, i) => i != index).ToList();
                if (RequiredProblem(nebula, type, remaining) is { } required)
                    return plan.Refuse(file, required.Message, volume, required.Detail);
                commands.Add(EditCommand.DeleteSection(section));
            }
            else
            {
                var keyLines = new List<(string Key, List<EntryView> Lines)>();
                var changed = KeyCommands(section, view, info, wanted, binary, defaults, keyLines);
                if (changed.Count > 0 && MovedAfterPanels(nebula, sections, IndexOf(all, section), keyLines) is { } moved)
                {
                    // The change gives the section its first shape, so it must come after the shape files.
                    commands.Add(EditCommand.DeleteSection(section));
                    commands.AddRange(AddSectionCommands(session, file, nebula, whole, type, moved, fixes, out refusal));
                    if (refusal != null)
                        return plan.Refuse(file, refusal.Message, volume, refusal.Detail);
                    fixes.Add(new PlannedFix(section,
                        moved.First(e => info.Key(e.Name) is { NamesShape: true } && e.Values.Count > 0).Name,
                        $"The edit moved [{type}] after [{VolumeSections.PanelsType}], so that the retail games find " +
                        "its shape."));
                }
                else
                    commands.AddRange(changed);
            }
        }
        else if (edit.Remove)
            notes.Add($"The file {file} has no [{type}] section. The edit did not change {label}.");
        else
        {
            var lines = NewSectionLines(info, wanted, binary, defaults);
            commands.AddRange(AddSectionCommands(session, file, nebula, whole, type, lines, fixes, out refusal));
            if (refusal != null)
                return plan.Refuse(file, refusal.Message, volume, refusal.Detail);
        }
        var fileChanged = commands.Count > 0;
        if (!edit.Remove && SceneSections.Is(type, VolumeSections.LightningType))
            notes.Add(NoBoltsShown);

        // A new fog color is also the nav map color of the zone of the item.
        var changes = new List<SectionRef>();
        var warnings = new List<Diagnostic>();
        if (SceneSections.Is(type, VolumeSections.FogType) && edit.MapColor &&
            wanted.FirstOrDefault(w => SceneSections.Is(w.Key, ColorKey)).Texts is [var color])
        {
            var zone = ScenePlans.ZoneOf(session, volume);
            if (zone != null && session.Get(zone) is { } zoneView &&
                (ScenePlans.Entries([(FogColorKey, color)], session.IsBinaryFile(zone.Path), out _) is not { } mapLine ||
                 !SameLines(zoneView.Lines(FogColorKey), mapLine)))
            {
                if (zoneView.ReadOnlyReason is { } reason)
                    return plan.Refuse(zone.Path, $"{zone.Id.Key}: {reason} Set map_color to false to keep the nav map " +
                                                  "color.", zone);
                commands.Add(EditCommand.SetLinesFromText(zone, FogColorKey, [color]));
                changes.Add(zone);
            }
            var others = session.FieldFiles.UsersOf(file).Where(u => !u.Equals(volume))
                .Select(u => ScenePlans.ZoneOf(session, u)?.Id.Key).OfType<string>()
                .Where(z => !SceneSections.Is(z, zone?.Id.Key ?? "")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (others.Count > 0 && commands.Count > 0)
                warnings.Add(Diagnostic.Warning(volume.Path, others.Count == 1
                    ? $"The zone {others[0]} of the other user of the file keeps its nav map color."
                    : $"The zones {SceneSections.Join(others)} of the other users of the file keep their nav map color.")
                    with { Target = volume });
        }

        if (fileChanged)
        {
            AskWhenShared(session, plan, file, volume);
            changes.InsertRange(0, [volume, .. session.FieldFiles.UsersOf(file).Where(u => !u.Equals(volume))]);
            plan.ChangedFiles = [file];
        }
        plan.Volume = volume;
        plan.File = file;
        plan.Changes = changes;
        plan.Fixes = fixes;
        plan.Warnings = warnings;
        plan.Notes = notes;
        plan.DefaultsWritten = defaults;
        plan.SelectAfter = volume;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>
    /// Plans the asteroids of an asteroid field, as one entry of the edit history. The entry is "Set the asteroids of
    /// &lt;item&gt;". The cube rows replace the <c>asteroid</c> lines of <c>[Cube]</c>, and the rotation lines of the
    /// cubes stay. The moving rows replace the <c>[DynamicAsteroids]</c> sections.
    /// </summary>
    /// <remarks>
    /// <para>The retail games clamp each position value of a cube asteroid to -1..1 and multiply it by half the cube
    /// size. Each retail line of a mine archetype has the kind mine, so a mine with the kind rock gives a warning. Only
    /// the moving asteroids drop mining loot, so loot without a moving asteroid gives a warning.</para>
    /// <para>A moving row of an asteroid that the file has already changes that section in place, so a patch writes
    /// only the changed lines. A change of a file that other items use asks first. Without a change, the plan changes
    /// nothing.</para>
    /// </remarks>
    /// <param name="field">The <c>[Asteroids]</c> section.</param>
    /// <param name="cube">The cube asteroids, or null to keep them. An empty list removes them.</param>
    /// <param name="moving">The moving asteroids, or null to keep them. An empty list removes them.</param>
    public static VolumePlan SetAsteroids(EditSession session, SectionRef field, IReadOnlyList<CubeRow>? cube,
        IReadOnlyList<MovingRow>? moving)
    {
        var plan = new VolumePlan("Set the asteroids");
        if (FieldTarget(session, plan, field) is not { } file)
            return plan;
        var label = Label(field);
        plan.Label = $"Set the asteroids of {label}";
        if (cube == null && moving == null)
            return plan.Refuse(file, "Give cube asteroids, moving asteroids or both.", field, MissionErrors.ValueMissing);
        var binary = session.IsBinaryFile(file);
        var whole = session.OpenDocument(file)?.IsWholeFile == true;
        var all = session.Sections(file);
        var commands = new List<EditCommand>();
        var warnings = new List<Diagnostic>();
        Refusal? refusal;

        if (cube != null)
        {
            if (CubeLines(session, cube, file, field, warnings, out refusal) is not { } texts)
                return plan.Refuse(file, refusal!.Message, field, refusal.Detail);
            if (ScenePlans.Entries(texts.Select(t => (AsteroidKey, t)), binary, out var error) is not { } lines)
                return plan.Refuse(file, error!, field, MissionErrors.FieldValue);
            var cubes = all.Where(s => SceneSections.Is(s.Id.Type, VolumeSections.CubeType)).ToList();
            if (!whole && cubes.Count > 1)
                return plan.Refuse(file, $"The file {file} has {Plural.Count(cubes.Count, "[Cube] section")}, so a patch " +
                                         "cannot change one. Call scene_make_volume_unique first.", field, NotPatchable);
            if (cubes.Count > 0)
            {
                var view = session.Get(cubes[0])!;
                if (view.ReadOnlyReason is { } reason)
                    return plan.Refuse(file, $"{cubes[0].Id}: {reason}", field);
                if (!SameLines(view.Lines(AsteroidKey), lines))
                    commands.Add(EditCommand.SetLinesFromText(cubes[0], AsteroidKey, texts));
            }
            else if (lines.Count > 0)
                commands.AddRange(AddSectionCommands(session, file, false, whole, VolumeSections.CubeType, lines, [],
                    out _));
        }

        if (moving != null)
        {
            if (MovingTexts(moving, out refusal) is not { } rows)
                return plan.Refuse(file, refusal!.Message, field, refusal.Detail);
            if (ReplaceKeyed(session, file, whole, binary, VolumeSections.MovingType, rows, MovingKeys, false,
                    commands) is { } problem)
                return plan.Refuse(file, problem.Message, field, problem.Detail);
            var loot = all.Any(s => SceneSections.Is(s.Id.Type, VolumeSections.LootType));
            if (loot && !moving.Any(r => r.Count > 0 && IsMovingAsteroid(session, r.Asteroid)))
                warnings.Add(Diagnostic.Warning(file, LootWithoutMovingRows) with { Target = field });
        }

        return Finish(session, plan, field, file, commands, warnings);
    }

    /// <summary>
    /// Plans the mining loot of an asteroid field, as one entry of the edit history. The entry is "Set the loot of
    /// &lt;item&gt;". The rows replace the <c>[LootableZone]</c> sections. Each row writes the four
    /// <c>dynamic_loot_*</c> keys, with one unit and the difficulty 1 when it gives no count and no difficulty.
    /// </summary>
    /// <remarks>
    /// <para>Retail facts: only a shot of the player that hits a moving asteroid can drop loot. The game picks the loot
    /// of the first zone in file order that holds the player, else the loot of the whole field. So the zone loot
    /// sections follow the order of the rows. A section out of that order moves as a delete and a new section. The
    /// retail games do not read the <c>asteroid_loot_*</c> keys, but a lower mod can. So a row of a zone that the file
    /// has already keeps them.</para>
    /// <para>OpenLancer Play drops no loot from asteroids, so each result has a note. Loot without a moving asteroid gives
    /// a warning. A zone names a zone of one system, so a file with owners in two systems refuses a loot zone. A change of
    /// a file that other items use asks first. Without a change, the plan changes nothing.</para>
    /// </remarks>
    /// <param name="field">The <c>[Asteroids]</c> section.</param>
    /// <param name="rows">The loot rows, the first zone first. At most one row has no zone. An empty list removes the
    /// loot.</param>
    public static VolumePlan SetLoot(EditSession session, SectionRef field, IReadOnlyList<LootRow> rows)
    {
        var plan = new VolumePlan("Set the loot");
        if (FieldTarget(session, plan, field) is not { } file)
            return plan;
        var label = Label(field);
        plan.Label = $"Set the loot of {label}";
        if (LootTexts(session, field, rows, out var refusal) is not { } lines)
            return plan.Refuse(file, refusal!.Message, field, refusal.Detail);
        // A row without a zone only removes the zone loot of the file, so no system gets a zone that it does not have.
        if (rows.Any(r => r.Zone != null) && OtherSystems(session, file, "A loot zone") is { } shared)
            return plan.Refuse(file, shared.Message, field, shared.Detail);
        var commands = new List<EditCommand>();
        var whole = session.OpenDocument(file)?.IsWholeFile == true;
        // A loot section keeps the lines of the cube asteroid loot. The zone loot follows the rows (see the remarks).
        if (ReplaceKeyed(session, file, whole, session.IsBinaryFile(file), VolumeSections.LootType, lines,
                [ZoneKey, .. LootKeys], true, commands) is { } problem)
            return plan.Refuse(file, problem.Message, field, problem.Detail);
        var warnings = new List<Diagnostic>();
        var moves = session.Sections(file).Where(s => SceneSections.Is(s.Id.Type, VolumeSections.MovingType))
            .Select(s => session.WorkingSection(s)!);
        if (rows.Count > 0 && !moves.Any(s => VolumeChecks.MovesRocks(s, n => IsMovingAsteroid(session, n))))
            warnings.Add(Diagnostic.Warning(file, LootWithoutMovingRows) with { Target = field });
        plan.Notes = [NoLootInPlay];
        return Finish(session, plan, field, file, commands, warnings);
    }

    /// <summary>The end of the asteroid plan and of the loot plan: the question for a shared file, the changes and the
    /// command.</summary>
    private static VolumePlan Finish(EditSession session, VolumePlan plan, SectionRef field, string file,
        List<EditCommand> commands, List<Diagnostic> warnings)
    {
        if (commands.Count > 0)
        {
            AskWhenShared(session, plan, file, field);
            plan.Changes = [field, .. session.FieldFiles.UsersOf(file).Where(u => !u.Equals(field))];
            plan.ChangedFiles = [file];
        }
        plan.Volume = field;
        plan.File = file;
        plan.Warnings = warnings;
        plan.SelectAfter = field;
        plan.Command = EditCommand.Group(plan.Label, commands, session.Snapshot());
        return plan;
    }

    /// <summary>The file of an asteroid field of a plan, or null when the plan refuses. A nebula, a read-only session
    /// and a read-only file refuse.</summary>
    private static string? FieldTarget(EditSession session, VolumePlan plan, SectionRef field)
    {
        if (session.ReadOnlyReason is { } locked)
        {
            plan.Refuse("", locked);
            return null;
        }
        if (TargetOf(session, plan, field) is not { } target)
            return null;
        if (target.Nebula)
        {
            plan.Refuse(target.File, $"{Cap(Label(field))} is a nebula. Give an asteroid field.", field, KindMismatch);
            return null;
        }
        if (ReadOnlyFile(session, target.File) is { } readOnly)
        {
            plan.Refuse(target.File, readOnly.Message, field, readOnly.Detail);
            return null;
        }
        return target.File;
    }

    /// <summary>
    /// The section of a kind of file with an id of <see cref="SectionIds"/>, or null with the refusal. An id of the
    /// other kind of file and an id that the plan does not set refuse. The refusal of a section that another plan
    /// changes names that plan.
    /// </summary>
    private static VolumeSection? EditedSection(bool nebula, string id, string label, out Refusal? refusal)
    {
        refusal = null;
        var name = id.Trim();
        if (SetIds.Contains(name))
        {
            if (VolumeSections.Of(nebula).FirstOrDefault(s => SceneSections.Is(s.Id, name)) is { } own)
                return own;
            refusal = new Refusal($"The section {name} belongs to {Article(!nebula)}. {Cap(label)} is " +
                                  $"{Article(nebula)}.", SectionOfOtherKind);
            return null;
        }
        var hint = name.ToLowerInvariant() switch
        {
            "holes" => " Use scene_cut_hole and scene_set_hole for the holes.",
            "dynamic_asteroids" => " Use scene_set_field_asteroids for the moving asteroids.",
            "loot" => " Use scene_set_field_loot for the mining loot.",
            "properties" or "exclusion_band" => " Use set_fields for this section.",
            _ => "",
        };
        refusal = new Refusal($"The edit does not set the section '{name}' of {label}.{hint} Give one of: " +
                              $"{string.Join(", ", SectionIds(nebula ? VolumeKind.Nebula : VolumeKind.AsteroidField))}.",
            MissionErrors.WordNotInSet);
        return null;
    }

    /// <summary>
    /// The lines of each key of a request, in the order of the keys of the section. The keys of the values come first,
    /// then the shape lines and their weights, and then the shape files. An empty list removes the key. Null with the
    /// refusal when a key is not valid, or when a value is not a line that a patch can hold.
    /// </summary>
    private static List<(string Key, List<string> Texts, List<EntryView> Lines)>? RequestLines(VolumeSection info,
        VolumeSectionEdit edit, bool binary, out Refusal? refusal)
    {
        refusal = null;
        var texts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var shapesKey = info.Keys.FirstOrDefault(k => k.Weights != null);
        foreach (var (key, text) in edit.Values)
        {
            var name = key.Trim();
            if (UseRowsText(info, shapesKey, name) is { } rows)
            {
                refusal = new Refusal(rows, UseRows);
                return null;
            }
            if (info.Key(name) is not { } known)
            {
                refusal = new Refusal($"The section {info.Id} has no key '{name}'. Its keys are: " +
                                      $"{string.Join(", ", info.Keys.Select(k => k.Name))}.", KeyUnknown);
                return null;
            }
            if (!texts.TryAdd(known.Name, text == null ? [] : [text.Trim()]))
            {
                refusal = new Refusal($"The request names the key '{known.Name}' more than one time.", MissionErrors.ValueKind);
                return null;
            }
        }
        if (edit.Shapes is { } shapes)
        {
            if (shapesKey == null)
            {
                refusal = new Refusal("Only the outer cloud and the inner clouds of a nebula take shapes. Give no shapes.",
                    MissionErrors.FieldValue);
                return null;
            }
            if (shapes.Count > VolumeSections.MaxShapes)
            {
                refusal = new Refusal($"The game uses at most {VolumeSections.MaxShapes} shapes. Give " +
                                      $"{VolumeSections.MaxShapes} rows or fewer.", ShapesLimit);
                return null;
            }
            for (var i = 0; i < shapes.Count; i++)
            {
                if (shapes[i].Shape.Trim().Length == 0 || shapes[i].Weight < 0)
                {
                    refusal = new Refusal($"shapes[{i}]: give the name of a shape and a weight of 0 or more.",
                        MissionErrors.FieldValue);
                    return null;
                }
            }
            texts[shapesKey.Name] = shapes.Select(s => s.Shape.Trim()).ToList();
            texts[shapesKey.Weights!] = shapes.Count == 0
                ? []
                : [string.Join(", ", shapes.Select(s => s.Weight.ToString(CultureInfo.InvariantCulture)))];
        }
        if (edit.Files is { } files)
        {
            if (!SceneSections.Is(info.Type, VolumeSections.PanelsType))
            {
                refusal = new Refusal("Only the texture panels take shape files. Give no files.", MissionErrors.FieldValue);
                return null;
            }
            if (files.FirstOrDefault(f => f.Trim().Length == 0) is { })
            {
                refusal = new Refusal("Each shape file needs a path. Give the path of each file.", MissionErrors.FieldValue);
                return null;
            }
            texts[PanelFileKey] = files.Select(f => f.Trim()).ToList();
        }

        var result = new List<(string Key, List<string> Texts, List<EntryView> Lines)>();
        foreach (var key in info.Keys.Where(k => texts.ContainsKey(k.Name)))
        {
            if (ScenePlans.Entries(texts[key.Name].Select(t => (key.Name, t)), binary, out var error) is not { } lines)
            {
                refusal = new Refusal($"'{key.Name}': {error}", MissionErrors.FieldValue);
                return null;
            }
            result.Add((key.Name, texts[key.Name], lines));
        }
        return result;
    }

    /// <summary>The key of the shape files of <c>[TexturePanels]</c>.</summary>
    private const string PanelFileKey = "file";

    /// <summary>Why a request cannot give a key as a value, because the request gives it as rows, or null.</summary>
    private static string? UseRowsText(VolumeSection info, VolumeKey? shapesKey, string key)
    {
        if (shapesKey != null && (SceneSections.Is(key, shapesKey.Name) || SceneSections.Is(key, shapesKey.Weights!)))
            return "Give the shapes and their weights in the argument shapes, not in the values.";
        if (SceneSections.Is(info.Type, VolumeSections.PanelsType) && SceneSections.Is(key, PanelFileKey))
            return "Give the shape files in the argument files, not in the values.";
        if (SceneSections.Is(info.Type, VolumeSections.CubeType) && SceneSections.Is(key, AsteroidKey))
            return "Give the cube asteroids with scene_set_field_asteroids, not in the values.";
        return null;
    }

    /// <summary>
    /// The commands that change the keys of a section of a volume file. Each key of the request whose lines differ gets
    /// its new lines, or goes. A line that makes a key necessary also adds the key when the section does not have it
    /// (see <see cref="VolumeKey.NeededWith"/>).
    /// </summary>
    /// <param name="defaults">Gets the keys that the commands write with a value of the rule data.</param>
    /// <param name="changes">Gets the new lines of each key that the commands change, in the order of the commands. An
    /// empty list removes the key.</param>
    private static List<EditCommand> KeyCommands(SectionRef section, SectionView view, VolumeSection info,
        IReadOnlyList<(string Key, List<string> Texts, List<EntryView> Lines)> wanted, bool binary, List<string> defaults,
        List<(string Key, List<EntryView> Lines)> changes)
    {
        var commands = new List<EditCommand>();
        foreach (var (key, texts, lines) in wanted)
        {
            if (SameLines(view.Lines(key), lines))
                continue;
            commands.Add(texts.Count == 0
                ? EditCommand.RemoveName(section, key)
                : EditCommand.SetLinesFromText(section, key, texts));
            changes.Add((key, lines));
        }
        foreach (var key in info.Keys.Where(k => k.PlayNeeds && k.NeededWith != null && k.NewValue != null))
        {
            if (wanted.Any(w => SceneSections.Is(w.Key, key.Name)) || view.Lines(key.Name).Count > 0)
                continue;
            var trigger = key.NeededWith!;
            var before = view.Lines(trigger).Any(l => l.Values.Count > 0);
            var after = wanted.FirstOrDefault(w => SceneSections.Is(w.Key, trigger)) is { Lines: { } given }
                ? given.Count > 0
                : before;
            if (before || !after)
                continue;
            commands.Add(EditCommand.SetLinesFromText(section, key.Name, [key.NewValue!]));
            changes.Add((key.Name, ScenePlans.Entries([(key.Name, key.NewValue!)], binary, out _)!));
            defaults.Add(key.Name);
        }
        return commands;
    }

    /// <summary>
    /// The lines of a section of a volume file after a change of its keys, or null. The lines come only when the change
    /// gives the section its first line that names a shape, and a <c>[TexturePanels]</c> section comes after it. The
    /// retail games look up a shape while they read its section, so the section must move after the panels.
    /// </summary>
    /// <param name="sections">The sections of the file in W.</param>
    /// <param name="index">The index of the section in <paramref name="sections"/>.</param>
    /// <param name="changes">The new lines of each key that the change sets.</param>
    private static List<EntryView>? MovedAfterPanels(bool nebula, IReadOnlyList<Section> sections, int index,
        IReadOnlyList<(string Key, List<EntryView> Lines)> changes)
    {
        var old = sections[index];
        if (VolumeSections.MustComeBefore(nebula, VolumeSections.PanelsType, old) ||
            !sections.Skip(index + 1).Any(s => SceneSections.Is(s.Name, VolumeSections.PanelsType)))
            return null;
        var result = old;
        foreach (var (key, lines) in changes)
            result = SectionEdits.WithLines(result, key, lines.Select(l => l.Values).ToList());
        return VolumeSections.MustComeBefore(nebula, VolumeSections.PanelsType, result)
            ? result.Select(e => new EntryView(e.Name, e.ToArray())).ToList()
            : null;
    }

    /// <summary>The lines of a new section of a volume file, in the order of its keys. These are the lines of the
    /// request, and each key that OpenLancer Play needs with a value of the rule data.</summary>
    /// <param name="defaults">Gets the keys that the lines hold with a value of the rule data.</param>
    private static List<EntryView> NewSectionLines(VolumeSection info,
        IReadOnlyList<(string Key, List<string> Texts, List<EntryView> Lines)> wanted, bool binary, List<string> defaults)
    {
        bool Has(string key) => wanted.FirstOrDefault(w => SceneSections.Is(w.Key, key)).Lines is { Count: > 0 };
        var lines = new List<EntryView>();
        foreach (var key in info.Keys)
        {
            if (wanted.FirstOrDefault(w => SceneSections.Is(w.Key, key.Name)).Lines is { } given)
            {
                lines.AddRange(given);
                continue;
            }
            var needed = key.PlayValue != null || key.PlayNeeds && (key.NeededWith == null || Has(key.NeededWith));
            if (!needed || key.NewValue is not { } value)
                continue;
            lines.AddRange(ScenePlans.Entries([(key.Name, value)], binary, out _)!);
            defaults.Add(key.Name);
        }
        return lines;
    }

    /// <summary>
    /// The commands that add a new section to a volume file. In a whole file of the active mod, the section goes after
    /// the sections of the retail order up to its own type. It also goes after each section that the retail games must
    /// read before it. In a patch, it goes at the end of the file. Then each section that the retail games must read
    /// after it moves after it, as a delete and a new section, and gets a fix.
    /// </summary>
    /// <param name="fixes">Gets a fix for each section that moves.</param>
    /// <param name="refusal">Why a section cannot move, or null.</param>
    private static List<EditCommand> AddSectionCommands(EditSession session, string file, bool nebula, bool whole,
        string type, IReadOnlyList<EntryView> lines, List<PlannedFix> fixes, out Refusal? refusal)
    {
        refusal = null;
        var all = session.Sections(file);
        var sections = session.WorkingSections(file)!;
        var added = SectionEdits.Build(type, lines);
        if (whole)
        {
            var order = VolumeSections.OrderOf(nebula, type);
            var place = 0;
            for (var i = 0; i < sections.Count; i++)
            {
                var other = VolumeSections.OrderOf(nebula, sections[i].Name);
                if (other >= 0 && other <= order || VolumeSections.MustComeBefore(nebula, sections[i].Name, added))
                    place = i + 1;
            }
            return
            [
                place < all.Count
                    ? EditCommand.InsertSection(file, type, lines, all[place])
                    : EditCommand.AddSection(file, type, lines),
            ];
        }

        List<EditCommand> commands = [EditCommand.AddSection(file, type, lines)];
        for (var i = 0; i < sections.Count; i++)
        {
            if (!VolumeSections.MustComeBefore(nebula, type, sections[i]))
                continue;
            var moved = all[i];
            var view = session.Get(moved)!;
            if (view.ReadOnlyReason is { } reason)
            {
                refusal = new Refusal($"The new [{type}] must come before {moved.Id}, but {moved.Id} cannot move: {reason}");
                return [];
            }
            commands.Add(EditCommand.DeleteSection(moved));
            commands.Add(EditCommand.AddSection(file, sections[i].Name, view.Entries));
            var shapes = SceneSections.Is(type, VolumeSections.PanelsType);
            var info = VolumeSections.Find(nebula, sections[i].Name)!;
            var key = shapes
                ? sections[i].First(e => info.Key(e.Name) is { NamesShape: true } && e.Count > 0).Name
                : sections[i].FirstOrDefault()?.Name ?? "";
            fixes.Add(new PlannedFix(moved, key, shapes
                ? $"The edit moved [{sections[i].Name}] after the new [{type}], so that the retail games find its shape."
                : $"The edit moved [{sections[i].Name}] after the new [{type}], so that the retail games tint it with " +
                  "the colors of the field."));
        }
        return commands;
    }

    /// <summary>
    /// Replaces the keyed sections of a type of a volume file with the sections of rows. A row with the key of a section
    /// changes that section in place: each key of <paramref name="keys"/> gets the lines of the row, or goes. The other
    /// lines of the section stay. A section without a row goes. A row without a section is a new section. A row with
    /// a null key is the section without a key line.
    /// </summary>
    /// <param name="rows">The key of each row, and the value text of each of its lines, with its key line first when it
    /// has one.</param>
    /// <param name="keys">The keys that the rows set, with the key line first.</param>
    /// <param name="ordered">True when the sections with a key line must follow the order of their rows. A section that
    /// is out of that order moves after the others, as a delete and a new section with the same other lines.</param>
    /// <returns>Why a section cannot change, or why a line is not valid, or null.</returns>
    private static Refusal? ReplaceKeyed(EditSession session, string file, bool whole, bool binary, string type,
        IReadOnlyList<(string? Key, List<(string Name, string Text)> Lines)> rows, IReadOnlyList<string> keys,
        bool ordered, List<EditCommand> commands)
    {
        var existing = session.Sections(file).Where(s => SceneSections.Is(s.Id.Type, type)).ToList();
        var news = new List<List<EntryView>>();
        var kept = new HashSet<SectionRef>();
        // The place among the existing sections of the last section with a key that stays at its place.
        var last = -1;
        var moving = false;
        foreach (var (key, lines) in rows)
        {
            if (ScenePlans.Entries(lines, binary, out var error) is not { } entries)
                return new Refusal(error!, MissionErrors.FieldValue);
            var place = existing.FindIndex(s => !kept.Contains(s) &&
                                                string.Equals(s.Id.Key, key, StringComparison.OrdinalIgnoreCase));
            if (place < 0)
            {
                news.Add(entries);
                moving |= ordered && key != null;
                continue;
            }
            var section = existing[place];
            kept.Add(section);
            var view = session.Get(section)!;
            if (ordered && key != null && (moving || place < last))
            {
                if (view.ReadOnlyReason is { } locked)
                    return new Refusal($"{section.Id}: {locked}");
                commands.Add(EditCommand.DeleteSection(section));
                news.Add(WithRowLines(type, view.Entries, keys, entries));
                moving = true;
                continue;
            }
            if (key != null)
                last = place;
            var changed = new List<EditCommand>();
            foreach (var name in keys.Skip(1))
            {
                var wanted = entries.Where(l => SceneSections.Is(l.Name, name)).ToList();
                if (!SameLines(view.Lines(name), wanted))
                    changed.Add(wanted.Count == 0
                        ? EditCommand.RemoveName(section, name)
                        : EditCommand.SetLinesFromText(section, name,
                            lines.Where(l => SceneSections.Is(l.Name, name)).Select(l => l.Text).ToList()));
            }
            if (changed.Count > 0 && view.ReadOnlyReason is { } reason)
                return new Refusal($"{section.Id}: {reason}");
            commands.AddRange(changed);
        }
        foreach (var section in existing.Where(s => !kept.Contains(s)))
        {
            if (session.Get(section)!.ReadOnlyReason is { } reason)
                return new Refusal($"{section.Id}: {reason}");
            commands.Add(EditCommand.DeleteSection(section));
        }
        foreach (var entries in news)
            commands.AddRange(AddSectionCommands(session, file, false, whole, type, entries, [], out _));
        return null;
    }

    /// <summary>The lines of a section in which each key of <paramref name="keys"/> has the lines of a row. The lines go
    /// at the first line of the key or at the end. The other lines stay.</summary>
    private static List<EntryView> WithRowLines(string type, IReadOnlyList<EntryView> entries,
        IReadOnlyList<string> keys, IReadOnlyList<EntryView> row)
    {
        var section = SectionEdits.Build(type, entries);
        foreach (var key in keys)
            section = SectionEdits.WithBlock(section, [key], row.Where(l => SceneSections.Is(l.Name, key)).ToList());
        return section.Select(e => new EntryView(e.Name, e.ToArray())).ToList();
    }

    /// <summary>
    /// The value texts of the <c>asteroid</c> lines of cube rows. Each position value must be from -1 to 1. Null with
    /// the refusal when a row is not valid. A mine archetype with the kind rock gives a warning.
    /// </summary>
    private static List<string>? CubeLines(EditSession session, IReadOnlyList<CubeRow> rows, string file,
        SectionRef field, List<Diagnostic> warnings, out Refusal? refusal)
    {
        refusal = null;
        var texts = new List<string>();
        for (var i = 0; i < rows.Count; i++)
        {
            var (asteroid, position, rotation, kind) = rows[i];
            asteroid = asteroid.Trim();
            if (asteroid.Length == 0)
            {
                refusal = new Refusal($"cube[{i}]: give the name of an asteroid or a mine.", MissionErrors.FieldValue);
                return null;
            }
            if (!Finite(rotation) || !Finite(position) ||
                new[] { position.X, position.Y, position.Z }.Any(v => v is < -1 or > 1))
            {
                refusal = new Refusal($"cube[{i}]: each position value must be from -1 to 1, a share of half the cube " +
                                      "size. Each rotation value must be a number.", MissionErrors.FieldValue);
                return null;
            }
            texts.Add($"{asteroid}, " +
                      ScenePlans.NumbersText([position.X, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z]) +
                      kind switch
                      {
                          CubeAsteroidKind.Mine => ", mine",
                          CubeAsteroidKind.InstantKill => ", instant_kill",
                          _ => "",
                      });
            if (kind == CubeAsteroidKind.Rock && session.Lists.List("asteroid_mine")?.Find(asteroid) != null)
                warnings.Add(Diagnostic.Warning(file, $"cube[{i}]: {asteroid} is a mine, but its kind is rock. Each " +
                                                      "retail line of a mine has the kind mine. Give the kind mine.")
                    with { Target = field });
        }
        return texts;
    }

    /// <summary>The value texts of the lines of the sections of moving rows, keyed by their asteroids. Null with the
    /// refusal when a row is not valid, or when two rows name one asteroid.</summary>
    private static List<(string? Key, List<(string Name, string Text)> Lines)>? MovingTexts(IReadOnlyList<MovingRow> rows,
        out Refusal? refusal)
    {
        refusal = null;
        var result = new List<(string?, List<(string, string)>)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var asteroid = row.Asteroid.Trim();
            if (asteroid.Length == 0)
            {
                refusal = new Refusal($"dynamic[{i}]: give the name of a moving asteroid.", MissionErrors.FieldValue);
                return null;
            }
            if (!seen.Add(asteroid))
            {
                refusal = new Refusal($"dynamic[{i}]: two rows name the moving asteroid {asteroid}. Give one row for each " +
                                      "moving asteroid.", MissionErrors.RepeatedNickname);
                return null;
            }
            float?[] numbers = [row.MaxVelocity, row.MaxAngularVelocity];
            if (row.Count < 0 || row.PlacementRadius < 0 || row.PlacementOffset < 0 ||
                numbers.Any(n => n is { } v && (!float.IsFinite(v) || v < 0)) || row.ColorShift is { } shift && !Finite(shift))
            {
                refusal = new Refusal($"dynamic[{i}]: the count, the distances, the speed and the spin must be 0 or more.",
                    MissionErrors.FieldValue);
                return null;
            }
            static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
            var texts = new List<(string, string)> { (AsteroidKey, asteroid), ("count", Whole(row.Count)) };
            if (row.PlacementRadius is { } radius)
                texts.Add(("placement_radius", Whole(radius)));
            if (row.PlacementOffset is { } offset)
                texts.Add(("placement_offset", Whole(offset)));
            if (row.MaxVelocity is { } velocity)
                texts.Add(("max_velocity", ScenePlans.NumbersText([velocity])));
            if (row.MaxAngularVelocity is { } spin)
                texts.Add(("max_angular_velocity", ScenePlans.NumbersText([spin])));
            if (row.ColorShift is { } color)
                texts.Add(("color_shift", ScenePlans.NumbersText([color.X, color.Y, color.Z])));
            result.Add((asteroid, texts));
        }
        return result;
    }

    /// <summary>The value texts of the lines of the sections of loot rows, keyed by their zones. Null with the refusal
    /// when a row is not valid, when two rows name one zone, or when two rows have no zone.</summary>
    private static List<(string? Key, List<(string Name, string Text)> Lines)>? LootTexts(EditSession session,
        SectionRef field, IReadOnlyList<LootRow> rows, out Refusal? refusal)
    {
        refusal = null;
        if (rows.Count(r => r.Zone == null) > 1)
        {
            refusal = new Refusal("Only one loot row can be for the whole field. Give a zone to the other rows.",
                TwoFieldRows);
            return null;
        }
        var system = SystemName(session, field.Path);
        var result = new List<(string?, List<(string, string)>)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            string? zone = null;
            if (row.Zone is { } given)
            {
                if (!SceneSections.Is(given.Id.Type, SceneSections.ZoneType) || !SceneSections.Is(given.Path, field.Path) ||
                    session.Get(given) == null || given.Id.Key == null)
                {
                    refusal = new Refusal($"loot[{i}]: {Name(given)} is not a zone of the system {system}. Give a zone of " +
                                          "the system of the field, or no zone for the whole field.",
                        MissionErrors.ItemNotFound);
                    return null;
                }
                zone = given.Id.Key;
                if (!seen.Add(zone))
                {
                    refusal = new Refusal($"loot[{i}]: two rows name the zone {zone}. Give one row for each zone.",
                        MissionErrors.RepeatedNickname);
                    return null;
                }
            }
            if (row.Commodity.Trim().Length == 0 || row.Container.Trim().Length == 0)
            {
                refusal = new Refusal($"loot[{i}]: give a commodity and a loot crate.", MissionErrors.FieldValue);
                return null;
            }
            var (least, most) = row.Count ?? (1, 1);
            if (least < 1 || most < least || row.Difficulty is < 1 or > 100)
            {
                refusal = new Refusal($"loot[{i}]: the least count must be 1 or more, and the most count must not be below " +
                                      "it. The difficulty must be from 1 to 100.", MissionErrors.FieldValue);
                return null;
            }
            var texts = new List<(string, string)>();
            if (zone != null)
                texts.Add((ZoneKey, zone));
            texts.Add((LootKeys[0], row.Container.Trim()));
            texts.Add((LootKeys[1], row.Commodity.Trim()));
            texts.Add((LootKeys[2], string.Create(CultureInfo.InvariantCulture, $"{least}, {most}")));
            texts.Add((LootKeys[3], (row.Difficulty ?? 1).ToString(CultureInfo.InvariantCulture)));
            result.Add((zone, texts));
        }
        return result;
    }

    /// <summary>Why a file cannot lose a section of a type, or null. The other sections of the file are
    /// <paramref name="remaining"/>.</summary>
    private static Refusal? RequiredProblem(bool nebula, string type, IReadOnlyList<Section> remaining)
    {
        if (remaining.Any(s => SceneSections.Is(s.Name, type)) || !VolumeSections.IsRequired(nebula, remaining, type))
            return null;
        if (SceneSections.Is(type, VolumeSections.FogType))
            return new Refusal("OpenLancer Play drops a nebula without fog, so the fog section cannot go. Set the fog " +
                               "distance, or set fog_far in the holes.", FogRequired);
        if (SceneSections.Is(type, VolumeSections.FieldType))
            return new Refusal("The cube asteroids and the far asteroids need the field section. Remove them first with " +
                               "scene_set_field_asteroids and scene_set_volume_section.", FieldRequired);
        var users = remaining.Where(s => VolumeSections.MustComeBefore(nebula, VolumeSections.PanelsType, s))
            .Select(s => $"[{s.Name}]").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new Refusal((users.Count == 1
            ? $"The section {users[0]} names shapes of the shape files."
            : $"The sections {SceneSections.Join(users)} name shapes of the shape files.") + " Remove the shapes first.",
            PanelsRequired);
    }

    /// <summary>True when the values of old lines are the values of new lines, in order.</summary>
    private static bool SameLines(IReadOnlyList<EntryView> old, IReadOnlyList<EntryView> lines) =>
        old.Count == lines.Count && old.Zip(lines).All(p =>
            p.First.Values.Count == p.Second.Values.Count &&
            p.First.Values.Zip(p.Second.Values).All(v => v.First.ToString() == v.Second.ToString()));

    /// <summary>The index of a section among the sections of its file.</summary>
    private static int IndexOf(IReadOnlyList<SectionRef> sections, SectionRef section)
    {
        for (var i = 0; i < sections.Count; i++)
        {
            if (sections[i].Equals(section))
                return i;
        }
        return -1;
    }

    /// <summary>True for a moving asteroid of the data lists.</summary>
    private static bool IsMovingAsteroid(EditSession session, string name) =>
        session.Lists.List("dynamic_asteroid")?.Find(name.Trim()) != null;

    /// <summary>True when each value of a vector is a number.</summary>
    private static bool Finite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
