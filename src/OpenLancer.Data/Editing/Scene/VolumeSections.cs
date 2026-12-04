using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer;
using LibreLancer.Data.Ini;

namespace OpenLancer.Data.Editing.Scene;

/// <summary>
/// The rule data of the sections of a nebula file and of an asteroid field file (content phase C6). Each section has
/// an id, a plain label and a tooltip, and so has each key (UI rules 1 and 9). The data also gives the keys that
/// OpenLancer Play needs, the keys that name shapes, the order rules of the retail games and the sections that a file
/// must have. The save checks of the volumes read it (see <see cref="VolumeChecks"/>).
/// </summary>
/// <remarks>
/// <para>Retail facts: the retail games look up a shape name while they read its section. So <c>[TexturePanels]</c>
/// must come before each section that names a shape. They tint the band and the far asteroids with the colors of
/// <c>[Field]</c> while they read them, so <c>[Field]</c> must come before <c>[Band]</c> and
/// <c>[AsteroidBillboards]</c>. They keep at most 8 shapes of a shape list.</para>
/// <para>The lists of each kind are in a retail order that keeps both order rules.</para>
/// <para>The retail games read the last line of each key of <c>[Lightning]</c>. They read one number for
/// <c>gap</c>, <c>size</c> and <c>duration</c>, and three numbers from 0 to 255 for <c>color</c>.</para>
/// </remarks>
internal static class VolumeSections
{
    /// <summary>The most shapes of one shape list that the retail games keep.</summary>
    public const int MaxShapes = 8;

    /// <summary>The section that names the shape files.</summary>
    public const string PanelsType = "TexturePanels";

    /// <summary>The section that holds the cube size and the fill distance of a field.</summary>
    public const string FieldType = "Field";

    /// <summary>The section of the fog of a nebula.</summary>
    public const string FogType = "Fog";

    /// <summary>The key of <c>[Fog]</c> that only OpenLancer Play reads. It shows the fog only with a value other than
    /// 0.</summary>
    public const string FogSwitch = "fog_enabled";

    /// <summary>The section of the far asteroids of a field.</summary>
    public const string BillboardsType = "AsteroidBillboards";

    /// <summary>The section of the moving asteroids of a field.</summary>
    public const string MovingType = "DynamicAsteroids";

    /// <summary>The section of the mining loot of a field.</summary>
    public const string LootType = "LootableZone";

    /// <summary>The section of the cube asteroids of a field.</summary>
    public const string CubeType = "Cube";

    /// <summary>The section of the lightning bolts of a nebula, which only the retail games read.</summary>
    public const string LightningType = "Lightning";

    /// <summary>The sections of a nebula file, in a retail order.</summary>
    public static IReadOnlyList<VolumeSection> Nebula { get; } =
    [
        Panels("A nebula"),
        new("fog", FogType, "Fog", "The fog inside the nebula. OpenLancer Play drops a nebula without this section.",
        [
            new(FogSwitch, "Fog on",
                "Only OpenLancer Play reads this key. Without this line, or with the value 0, OpenLancer Play shows no " +
                "fog. The retail games always show the fog. Use the value 1.") { PlayValue = "1" },
            new("near", "Fog start", "The distance in meters at which the fog starts."),
            new("distance", "Fog distance", "The distance in meters at which the fog hides everything."),
            new("color", "Fog color", "The color of the fog, from 0 to 255 for red, green and blue."),
        ]) { Required = true },
        new("exterior", "Exterior", "Outer cloud", "The cloud that shows the nebula from outside its zone.",
        [
            Shapes("shape", "Outer puff shapes", "The shapes of the puffs around the zone. Each line names one shape.",
                "shape_weights"),
            new("shape_weights", "Outer puff weights",
                "One weight for each outer puff shape, in the order of the shapes. A larger weight shows the shape " +
                "more often."),
            new("fill_shape", "Fill shape", "The shape that fills the zone when the player sees it from outside.")
                { NamesShape = true },
            new("plane_slices", "Plane slices", "The number of planes of the outer cloud. OpenLancer Play does not use it.")
                { PlayReads = false },
            new("bit_radius", "Outer puff radius", "The radius of an outer puff in meters.")
                { PlayNeeds = true, NeededWith = "shape", CommonValue = "10000" },
            new("bit_radius_random_variation", "Outer puff size variation",
                "How much the size of an outer puff changes, from 0 to 0.9999. The value 0.2 gives sizes from 80 to " +
                "120 percent."),
            new("min_bits", "Fewest outer puffs", "The fewest outer puffs in each of the three rings of the cloud.")
                { PlayNeeds = true, NeededWith = "shape", RetailDefault = "4" },
            new("max_bits", "Most outer puffs", "The most outer puffs in each of the three rings of the cloud.")
                { PlayNeeds = true, NeededWith = "shape", RetailDefault = "8" },
            new("move_bit_percent", "Outer puff height change",
                "How far an outer puff can move up or down, as a share of the height of the zone."),
            new("equator_bias", "Equator bias", "How much the outer puffs gather at the middle of the zone. OpenLancer " +
                "Play does not use it.") { PlayReads = false },
            new("color", "Outer cloud color", "The color of the outer puffs, from 0 to 255 for red, green and blue."),
            new("opacity", "Outer cloud opacity", "How solid the outer cloud is. OpenLancer Play does not use it.")
                { PlayReads = false },
        ]),
        new("nebula_light", "NebulaLight", "Light inside", "The light inside the nebula.",
        [
            new("ambient", "Ambient light", "The color of the light on each object inside the nebula."),
            new("sun_burnthrough_intensity", "Sun brightness", "How bright the sun is inside the nebula."),
            new("sun_burnthrough_scaler", "Sun brightness scale", "How fast the sun gets brighter near it."),
        ]),
        new("clouds", "Clouds", "Inner clouds", "The cloud puffs that the player flies through inside the nebula.",
        [
            new("max_distance", "Puff distance", "The distance in meters up to which the puffs show.")
                { PlayNeeds = true, NeededWith = "puff_shape", RetailDefault = "1500" },
            new("puff_count", "Puff count", "The number of puffs around the player.")
                { PlayNeeds = true, NeededWith = "puff_shape", RetailDefault = "0" },
            new("puff_radius", "Puff radius", "The radius of a puff in meters.")
                { PlayNeeds = true, NeededWith = "puff_shape", RetailDefault = "50" },
            new("puff_colora", "Puff color A", "The first color of the puffs, from 0 to 255 for red, green and blue.")
                { PlayNeeds = true, NeededWith = "puff_shape", CommonValue = "100, 100, 100" },
            new("puff_colorb", "Puff color B", "The second color of the puffs, from 0 to 255 for red, green and blue.")
                { PlayNeeds = true, NeededWith = "puff_shape", CommonValue = "20, 20, 20" },
            new("puff_max_alpha", "Puff opacity", "How solid a puff is, from 0 to 1."),
            Shapes("puff_shape", "Puff shapes", "The shapes of the puffs. Each line names one shape.", "puff_weights"),
            new("puff_weights", "Puff weights",
                "One weight for each puff shape, in the order of the shapes. A larger weight shows the shape more often."),
            new("puff_drift", "Puff drift", "How fast the puffs move.")
                { PlayNeeds = true, NeededWith = "puff_shape", RetailDefault = "0" },
            new("near_fade_distance", "Near fade distances",
                "The two distances in meters between which a puff near the player fades out.")
                { PlayNeeds = true, NeededWith = "puff_shape", Values = 2, RetailDefault = "50, 100" },
            new("lightning_intensity", "Cloud flash brightness", "How bright a flash in the puffs is.")
                { PlayNeeds = true, NeededWith = "lightning_duration", RetailDefault = "1" },
            new("lightning_color", "Cloud flash color", "The color of a flash in the puffs.")
                { PlayNeeds = true, NeededWith = "lightning_duration", CommonValue = "65, 25, 85" },
            new("lightning_gap", "Time between cloud flashes", "The seconds between two flashes in the puffs.")
                { PlayNeeds = true, NeededWith = "lightning_duration", CommonValue = "20" },
            new("lightning_duration", "Cloud flash duration",
                "The seconds that a flash in the puffs lasts. With this key, the puffs flash."),
        ]),
        new("background_lightning", "BackgroundLightning", "Background lightning",
            "Flashes that light the whole fog of the nebula.",
        [
            new("duration", "Flash duration", "The seconds that a flash lasts."),
            new("gap", "Time between flashes", "The seconds between two flashes."),
            new("color", "Flash color", "The color of a flash."),
        ]),
        new("dynamic_lightning", "DynamicLightning", "Lightning near the player",
            "Flashes near the player inside the nebula.",
        [
            new("gap", "Time between flashes", "The seconds between two flashes."),
            new("duration", "Flash duration", "The seconds that a flash lasts."),
            new("color", "Flash color", "The color of a flash."),
            new("ambient_intensity", "Flash light", "How much a flash lights the objects near the player."),
            new("intensity_increase", "Flash brightness increase", "How much brighter a flash gets."),
        ]),
        new("lightning", LightningType, "Lightning bolts",
            "Lightning bolts. With a gap above 0, the retail games show no bolt. OpenLancer Play does not read this " +
            "section.",
        NoPlay(
        [
            new("gap", "Time between bolts",
                "The seconds between two bolts. With a value above 0, the retail games show no bolt.")
                { RetailType = typeof(float) },
            new("color", "Bolt color", "The color of a bolt, from 0 to 255 for red, green and blue.")
                { RetailType = typeof(Color3f) },
            new("size", "Bolt size", "The size of a bolt.") { RetailType = typeof(float) },
            new("duration", "Bolt duration", "The seconds that a bolt lasts.") { RetailType = typeof(float) },
        ])) { RetailOnly = true },
        Properties("nebula"),
        new("holes", "Exclusion Zones", "Holes",
            "The holes of the nebula. Each hole starts with an exclusion line that names a zone of the system.",
        [
            new("exclude", "Hole zone", "A zone of the system that is a hole. It starts a new hole, as exclusion does."),
            new("exclusion", "Hole zone", "A zone of the system that is a hole. Each such line starts a new hole."),
            new("fog_far", "Fog distance in the hole", "The fog distance in meters inside the hole."),
            new("fog_near", "Fog start in the hole", "The fog start in meters inside the hole."),
            new("shell_scalar", "Wall size", "The size of the wall model, as a share of the size of the hole."),
            new("max_alpha", "Wall opacity", "How solid the wall of the hole is, from 0 to 1."),
            new("color", "Wall color", "The color of the wall of the hole."),
            new("exclusion_tint", "Wall tint", "The tint of the wall of the hole."),
            new("zone_shell", "Wall model", "The model of the wall at the edge of the hole."),
        ]),
    ];

    /// <summary>The sections of an asteroid field file, in a retail order.</summary>
    public static IReadOnlyList<VolumeSection> Field { get; } =
    [
        Panels("An asteroid field"),
        new("field", FieldType, "Field",
            "The cube grid of the asteroids near the player, and the colors of the field. The cube asteroids and the far " +
            "asteroids need this section.",
        [
            new("cube_size", "Cube size",
                "The size in meters of one cube of the grid. Each cube holds the cube asteroids. The value must be 1 or " +
                "more."),
            new("fill_dist", "Fill distance", "The distance in meters around the player that the cubes fill."),
            new("tint_field", "Field tint", "One color for the diffuse and the ambient light of the asteroids."),
            new("max_alpha", "Asteroid opacity", "How solid the far asteroids are, from 0 to 1."),
            new("diffuse_color", "Diffuse color", "The color of the light on the asteroids."),
            new("ambient_color", "Ambient color", "The color of the ambient light on the asteroids."),
            new("ambient_increase", "Ambient increase", "The light that the field adds to the ambient light."),
            new("empty_cube_frequency", "Empty cube share", "The share of the cubes that hold no asteroids, from 0 to 1."),
            new("contains_fog_zone", "Has a fog zone", "True when a fog zone is in the field."),
        ]),
        new("cube_rotation", CubeType, "Asteroid cube",
            "The asteroids in each cube of the grid, and the rotations of the cubes.",
        [
            new("xaxis_rotation", "Rotations about X",
                "Four angles in degrees. The game turns each cube about the X axis by one of them."),
            new("yaxis_rotation", "Rotations about Y",
                "Four angles in degrees. The game turns each cube about the Y axis by one of them."),
            new("zaxis_rotation", "Rotations about Z",
                "Four angles in degrees. The game turns each cube about the Z axis by one of them."),
            new("asteroid", "Cube asteroid",
                "One asteroid in each cube: the asteroid, its position and its rotation in degrees. Each position value " +
                "is a share of half the cube size, from -1 to 1."),
        ]),
        Band("band", "Band", "Band", "A flat ring of asteroids at the edge of the field."),
        Band("exclusion_band", "ExclusionBand", "Hole band",
            "A flat ring of asteroids around a hole. OpenLancer Play does not read this section."),
        new("asteroid_billboards", BillboardsType, "Far asteroids",
            "Flat pictures of asteroids far from the player. They need [Field] with a fill distance of 1 or more.",
        [
            new("count", "Far asteroid count",
                "The number of far asteroids around the player. Without this line, OpenLancer Play draws no far " +
                "asteroids."),
            new("start_dist", "Start distance", "The distance in meters from the player at which far asteroids start.")
                { PlayNeeds = true, NeededWith = "count", CommonValue = "1000" },
            new("fade_dist_percent", "Fade share", "The share of the distance in which a far asteroid fades in.")
                { PlayNeeds = true, NeededWith = "count", RetailDefault = "0.3" },
            new("shape", "Far asteroid shape", "The shape of the far asteroids.") { NamesShape = true },
            new("color_shift", "Color shift", "Three multipliers for the red, green and blue of the far asteroids."),
            new("ambient_intensity", "Ambient brightness", "How bright the far asteroids are in the ambient light."),
            new("size", "Size range", "The smallest and the largest size of a far asteroid in meters.")
                { PlayNeeds = true, NeededWith = "count", Values = 2, CommonValue = "40, 110" },
        ]) { TintedByField = true },
        new("dynamic_asteroids", MovingType, "Moving asteroids",
            "Small asteroids that move near the player. Only they drop mining loot in the retail games.",
        [
            new("asteroid", "Moving asteroid", "The moving asteroid archetype."),
            new("count", "Moving asteroid count", "The number of moving asteroids near the player."),
            new("placement_radius", "Placement radius", "The distance in meters from the player in which they appear."),
            new("placement_offset", "Placement offset", "The distance in meters from the player at which they start."),
            new("max_velocity", "Top speed", "The highest speed of a moving asteroid in meters a second."),
            new("max_angular_velocity", "Top spin", "The highest spin of a moving asteroid."),
            new("color_shift", "Color shift", "Three multipliers for the red, green and blue of the asteroids."),
        ]),
        new("loot", LootType, "Mining loot",
            "What a moving asteroid drops when a shot of the player hits it. Without a zone line, the loot is for the " +
            "whole field. OpenLancer Play drops no loot.",
        NoPlay(
        [
            new("zone", "Loot zone", "A zone of the system. The loot is for this part of the field."),
            Unread("asteroid_loot_container", "Cube asteroid crate"),
            Unread("asteroid_loot_commodity", "Cube asteroid commodity"),
            new("dynamic_loot_container", "Loot crate", "The crate that holds the loot."),
            new("dynamic_loot_commodity", "Loot commodity", "The commodity that a hit drops."),
            Unread("asteroid_loot_count", "Cube asteroid loot count"),
            new("dynamic_loot_count", "Loot count", "The least and the most units of one drop."),
            Unread("asteroid_loot_difficulty", "Cube asteroid loot difficulty"),
            new("dynamic_loot_difficulty", "Loot difficulty",
                "The chance of a drop for each hit is 1 in this value, from 1 to 100."),
        ])),
        Properties("asteroid field"),
        new("holes", "Exclusion Zones", "Holes",
            "The holes of the field. Each hole starts with an exclusion line that names a zone of the system.",
        [
            new("exclude", "Hole zone", "A zone of the system that is a hole. It starts a new hole, as exclusion does."),
            new("exclusion", "Hole zone", "A zone of the system that is a hole. Each such line starts a new hole."),
            new("exclude_billboards", "No far asteroids", "True to show no far asteroids in the hole."),
            new("exclude_dynamic_asteroids", "No moving asteroids",
                "True to show no moving asteroids in the hole. The retail games read it only for a sphere or an " +
                "ellipsoid hole."),
            new("empty_cube_frequency", "Empty cube share", "The share of the cubes in the hole that hold no asteroids."),
            new("billboard_count", "Far asteroid count", "The number of far asteroids in the hole."),
        ]),
    ];

    /// <summary>The sections of a kind of volume file.</summary>
    public static IReadOnlyList<VolumeSection> Of(bool nebula) => nebula ? Nebula : Field;

    /// <summary>True for a shape file of the texture panels: a file with a <c>[Texture]</c> or a <c>[Shape]</c>
    /// section. Such a file can be in the folders of the nebula and field files, but no nebula or field names it as its
    /// file.</summary>
    public static bool IsShapeFile(IReadOnlyList<Section> sections) =>
        sections.Any(s => Is(s.Name, "Texture") || Is(s.Name, "Shape"));

    /// <summary>The section of a type in a kind of volume file, without letter case, or null.</summary>
    public static VolumeSection? Find(bool nebula, string type) =>
        Of(nebula).FirstOrDefault(s => s.Type.Equals(type, StringComparison.OrdinalIgnoreCase));

    /// <summary>The place of a section type in the retail order of a kind of volume file, without letter case. It is -1
    /// when the kind has no such section.</summary>
    public static int OrderOf(bool nebula, string type)
    {
        var sections = Of(nebula);
        for (var i = 0; i < sections.Count; i++)
        {
            if (Is(sections[i].Type, type))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// True when the retail games must read a section of type <paramref name="first"/> before
    /// <paramref name="second"/>. <c>[TexturePanels]</c> comes before each section with a line that names a shape.
    /// <c>[Field]</c> comes before each section that it tints.
    /// </summary>
    public static bool MustComeBefore(bool nebula, string first, Section second)
    {
        if (Find(nebula, second.Name) is not { } info)
            return false;
        if (Is(first, PanelsType))
            return second.Any(e => info.Key(e.Name) is { NamesShape: true } && e.Count > 0);
        return Is(first, FieldType) && info.TintedByField;
    }

    /// <summary>
    /// True when a volume file needs a section of a type, by the sections that it holds. A nebula file needs
    /// <c>[Fog]</c>, because OpenLancer Play drops a nebula without it. A field file needs <c>[Field]</c> while
    /// <c>[Cube]</c> has asteroids or <c>[AsteroidBillboards]</c> exists. Each file needs <c>[TexturePanels]</c> while
    /// a section names a shape.
    /// </summary>
    public static bool IsRequired(bool nebula, IReadOnlyList<Section> sections, string type)
    {
        if (Find(nebula, type) is not { } info)
            return false;
        if (info.Required)
            return true;
        if (info.Type.Equals(FieldType, StringComparison.OrdinalIgnoreCase))
            return sections.Any(s => Is(s.Name, BillboardsType) || Is(s.Name, CubeType) && s.Any(e => Is(e.Name, "asteroid")));
        if (info.Type.Equals(PanelsType, StringComparison.OrdinalIgnoreCase))
            return sections.Any(s => Find(nebula, s.Name) is { } other &&
                                     s.Any(e => other.Key(e.Name) is { NamesShape: true } && e.Count > 0));
        return false;
    }

    private static VolumeSection Panels(string kind) =>
        new("texture_panels", PanelsType, "Shape files",
            $"{kind} finds its shapes in these files. This section must come before each section that names a shape.",
        [
            new("file", "Shape file", "A file with [Texture] sections. Each line names one file."),
        ]);

    private static VolumeSection Properties(string kind) =>
        new("properties", "properties", "Properties",
            $"Flags of the {kind}. No game reads this section, and only other tools show it.",
        [
            new("flag", "Property flag", "A flag such as rock_objects. No game reads it.") { PlayReads = false },
        ]);

    private static VolumeSection Band(string id, string type, string label, string tooltip)
    {
        IReadOnlyList<VolumeKey> keys =
        [
            new("zone", "Band zone", "The zone that the band goes around."),
            new("render_parts", "Band parts", "The number of parts of the band.") { PlayNeeds = id == "band", RetailDefault = "1" },
            new("shape", "Band shape", "The shape of the band texture.") { NamesShape = true },
            new("height", "Band height", "The height of the band in meters.") { PlayNeeds = id == "band", RetailDefault = "1000" },
            new("offset_dist", "Band offset", "The distance in meters between the band and the edge of the zone."),
            new("fade", "Band fade distances", "Four distances in meters at which the band fades in and out.")
                { PlayNeeds = id == "band", Values = 4, RetailDefault = "1500, 2500, 100000, 130000" },
            new("texture_aspect", "Texture aspect", "How often the texture repeats around the band."),
            new("color_shift", "Color shift", "Three multipliers for the red, green and blue of the band."),
            new("ambient_intensity", "Ambient brightness", "How bright the band is in the ambient light."),
            new("cull_mode", "Cull mode", "Which side of the band the game draws."),
            new("vert_increase", "Vertex increase", "How many more points the band shape gets."),
        ];
        // OpenLancer Play draws only the band of the field.
        return new VolumeSection(id, type, label, tooltip, id == "band" ? keys : NoPlay(keys)) { TintedByField = id == "band" };
    }

    /// <summary>The keys with <see cref="VolumeKey.PlayReads"/> false.</summary>
    private static IReadOnlyList<VolumeKey> NoPlay(IReadOnlyList<VolumeKey> keys) =>
        keys.Select(k => k with { PlayReads = false }).ToList();

    private static VolumeKey Shapes(string name, string label, string tooltip, string weights) =>
        new(name, label, tooltip) { NamesShape = true, Weights = weights };

    private static VolumeKey Unread(string name, string label) =>
        new(name, label, "The retail games do not read this key. Only the moving asteroids drop loot.");

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One section type of a nebula file or of an asteroid field file.</summary>
/// <param name="Id">The id of the section in the agent tools, for example <c>fog</c>.</param>
/// <param name="Type">The section header, for example <c>Fog</c>.</param>
/// <param name="Label">The plain name of the section.</param>
/// <param name="Tooltip">What the section does.</param>
/// <param name="Keys">The keys of the section.</param>
internal sealed record VolumeSection(string Id, string Type, string Label, string Tooltip, IReadOnlyList<VolumeKey> Keys)
{
    /// <summary>True when each file of the kind needs the section.</summary>
    public bool Required { get; init; }

    /// <summary>True for a section that only the retail games read. The engine has no schema for it, so its schema
    /// comes from the types that the retail games read (see <see cref="RetailSchema"/>). Each of its keys has a
    /// <see cref="VolumeKey.RetailType"/>.</summary>
    public bool RetailOnly { get; init; }

    /// <summary>
    /// The schema of a <see cref="RetailOnly"/> section from the <see cref="VolumeKey.RetailSchema"/> of its keys, or
    /// null for another section. So the Inspector rows, the raw INI block and the save checks check its values as they
    /// check the values of the other sections. The engine has no class for the section, so the schema names
    /// <see cref="object"/>.
    /// </summary>
    public SectionSchema? RetailSchema =>
        RetailOnly ? new SectionSchema(typeof(object), Keys.Select(k => k.RetailSchema).OfType<KeySchema>().ToList()) : null;

    /// <summary>True for a section that the retail games tint with the colors of <c>[Field]</c>, so <c>[Field]</c> must
    /// come before it.</summary>
    public bool TintedByField { get; init; }

    /// <summary>True when a key of the section names shapes, so <c>[TexturePanels]</c> must come before it.</summary>
    public bool NamesShapes => Keys.Any(k => k.NamesShape);

    /// <summary>The key of a name, without letter case, or null.</summary>
    public VolumeKey? Key(string name) => Keys.FirstOrDefault(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One key of a section of a volume file.</summary>
/// <param name="Name">The INI key.</param>
/// <param name="Label">The plain name of the key.</param>
/// <param name="Tooltip">What the key does.</param>
internal sealed record VolumeKey(string Name, string Label, string Tooltip)
{
    /// <summary>True when OpenLancer Play drops the volume without this key (see <see cref="NeededWith"/>). A new
    /// section gets each such key, and each key with a <see cref="PlayValue"/>.</summary>
    public bool PlayNeeds { get; init; }

    /// <summary>
    /// The value that OpenLancer Play needs on the line of a key that the retail games do not read, or null. With this
    /// value, OpenLancer Play shows what the retail games show. A new section gets the line with this value.
    /// </summary>
    public string? PlayValue { get; init; }

    /// <summary>The key whose line makes <see cref="PlayNeeds"/> apply, or null when it always applies.</summary>
    public string? NeededWith { get; init; }

    /// <summary>The number of values that OpenLancer Play reads from the line.</summary>
    public int Values { get; init; } = 1;

    /// <summary>The value that the retail games use without the line, or null when it is not known.</summary>
    public string? RetailDefault { get; init; }

    /// <summary>
    /// The most frequent value of the key in the retail files that a system names, or null. A plan writes it for a key
    /// that OpenLancer Play needs when the retail games have no known default (see <see cref="NewValue"/>). When the
    /// two retail games differ, it is the value of vanilla 1.1.
    /// </summary>
    public string? CommonValue { get; init; }

    /// <summary>
    /// The value that a plan writes when a section needs the key and the request does not give it:
    /// <see cref="PlayValue"/>, else <see cref="RetailDefault"/>, else <see cref="CommonValue"/>. A new section needs
    /// each key with <see cref="PlayNeeds"/> or a <see cref="PlayValue"/>.
    /// </summary>
    public string? NewValue => PlayValue ?? RetailDefault ?? CommonValue;

    /// <summary>True when the lines of the key name shapes of the shape files.</summary>
    public bool NamesShape { get; init; }

    /// <summary>
    /// False when the value of the key has no effect in OpenLancer Play. Examples are the plane slices of the outer
    /// cloud, the hole band and the mining loot. A key that OpenLancer Play does not use and the retail games do not read
    /// (see <see cref="KeySchema.RetailReads"/>) has no effect in any game.
    /// </summary>
    public bool PlayReads { get; init; } = true;

    /// <summary>The key of the weights of the shapes of this key, or null. The retail games keep at most
    /// <see cref="VolumeSections.MaxShapes"/> shapes of such a key.</summary>
    public string? Weights { get; init; }

    /// <summary>
    /// The type that the retail games read from one line of a key of a <see cref="VolumeSection.RetailOnly"/> section,
    /// for example <see cref="float"/> or <see cref="Color3f"/>. Null for a key of another section, because the schema
    /// of the engine gives its type.
    /// </summary>
    public Type? RetailType { get; init; }

    /// <summary>
    /// The schema of the key from <see cref="RetailType"/>, or null without it. The retail games read the last line of
    /// such a key, so the schema takes one line. A color needs three values.
    /// </summary>
    public KeySchema? RetailSchema => RetailType is { } type
        ? new KeySchema(Name, type, false, false, type == typeof(Color3f) ? 3 : 1, false, null)
        : null;
}
