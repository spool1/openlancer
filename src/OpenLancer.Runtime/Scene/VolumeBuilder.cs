using System;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data;
using LibreLancer.Data.GameData.World;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using Universe = LibreLancer.Data.Schema.Universe;

namespace OpenLancer.Runtime.Scene;

/// <summary>
/// Builds a nebula or an asteroid field of the scene world from W (content phase C7). The Scene then shows a new,
/// copied or changed volume at once, before the save.
/// </summary>
/// <remarks>
/// <para>A volume is a <c>[Nebula]</c> or an <c>[Asteroids]</c> section of a system file. Its <c>zone</c> line names
/// its zone, and its <c>file</c> line names its nebula file or asteroid field file. The builder takes the text of the
/// file in W (see <see cref="EditSession.VolumeFileText"/>) and parses it with the generated parser of the engine.
/// That parser keeps each hole of the chunked <c>[Exclusion Zones]</c>. The parse gets no file system, so it reads no
/// other file. Then the builder sets the zone and the file, as the parse of a system file does. Then the engine builds
/// the item (<see cref="GameItemDb.GetNebula"/> and <see cref="GameItemDb.GetAsteroidField"/>).</para>
/// <para>A check error of the section gives a problem and no item. So does a check error of a section of the file that
/// the active mod adds or changes. The scene then keeps the last valid state of the volume, as it does for an object.
/// A new volume has no such state, so the Scene does not show it until the error is gone. A file that the engine cannot
/// read or build also gives a problem, never an exception.</para>
/// </remarks>
public static class VolumeBuilder
{
    private const string NebulaType = "Nebula";

    /// <summary>The engine reads text files with a byte order mark as UTF-8, so each text of W reads back as it
    /// is.</summary>
    private static readonly Encoding TextEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    /// <summary>
    /// Builds the nebula or the asteroid field of a volume section of W.
    /// </summary>
    /// <param name="items">The game data that <paramref name="system"/> came from. Its file system gives the shape
    /// files and the models, as at a load of the data.</param>
    /// <param name="system">The system that holds the zones of the volume and of its holes.</param>
    /// <param name="section">A <c>[Nebula]</c> or <c>[Asteroids]</c> section of the system file.</param>
    /// <param name="shown">True when the Scene shows an item of the section now. A problem then keeps its last valid
    /// state. False for a new volume, which the Scene does not show until the problem is gone.</param>
    public static VolumeBuild Build(EditSession session, GameItemDb items, StarSystem system, SectionRef section,
        bool shown)
    {
        var nebula = section.Id.Type.Equals(NebulaType, StringComparison.OrdinalIgnoreCase);
        var word = nebula ? "nebula" : "asteroid field";
        // What the Scene shows while a check error stops the build.
        var kept = shown
            ? $"The Scene shows the last valid state of this {word}."
            : $"The Scene does not show this new {word} yet.";
        if (session.Get(section) is not { } view)
            return VolumeBuild.Fail($"The Scene cannot show this {word}, because its section does not exist.", null);
        if (FirstError(session, section) is { } error)
            return VolumeBuild.Fail(error.Key == null
                ? $"{kept} Correct the error first."
                : $"{kept} Correct the error of '{error.Key}' first.",
                error.Key);
        if (SceneLines.LastText(view, "zone") is not { } zone)
            return VolumeBuild.Fail($"The Scene cannot show this {word}, because its section names no zone.", "zone");
        if (!system.ZoneDict.ContainsKey(zone))
            return VolumeBuild.Fail($"The Scene cannot show this {word}, because the system has no zone {zone}.", "zone");
        if (SceneLines.LastText(view, "file") is not { } file)
            return VolumeBuild.Fail($"The Scene cannot show this {word}, because its section names no file.", "file");
        if (Source(session, file) is not { } source)
            return VolumeBuild.Fail($"The Scene cannot show this {word}, because the file {file} does not exist.", "file");
        var (path, text) = (source.Path, source.Text);
        foreach (var fileSection in session.Sections(path))
        {
            // The checks give an error only for a section that the active mod adds or changes. A problem of the base game
            // or of a lower mod does not stop the build.
            if (session.Get(fileSection) is { IsChanged: true } && FirstError(session, fileSection) is { } fileError)
                return VolumeBuild.Fail(fileError.Key == null
                    ? $"{kept} Correct the error of {fileSection.Id} in the file {file} first."
                    : $"{kept} Correct the error of '{fileError.Key}' of {fileSection.Id} in the file {file} first.",
                    "file");
        }

        Universe.ZoneReference parsed = nebula ? new Universe.Nebula() : new Universe.AsteroidField();
        try
        {
            using var stream = new MemoryStream(TextEncoding.GetPreamble().Concat(TextEncoding.GetBytes(text)).ToArray());
            if (parsed is Universe.Nebula parsedNebula)
                parsedNebula.ParseIni(stream, path);
            else
                ((Universe.AsteroidField)parsed).ParseIni(stream, path);
        }
        catch (Exception e)
        {
            return VolumeBuild.Fail($"The engine cannot read the file {file} of this {word}: {e.Message}", "file");
        }
        parsed.ZoneName = zone;
        parsed.IniFile = file;
        // The engine reads these sections without a check.
        if (parsed is Universe.Nebula { Fog: null })
            return VolumeBuild.Fail($"The Scene cannot show this nebula, because its file {file} has no [Fog] section. " +
                                    "The engine needs it.", "file");
        if (parsed is Universe.AsteroidField
            {
                AsteroidBillboards: { Count: not null } and not { StartDist: not null, FadeDistPercent: not null, Size: not null },
            })
            return VolumeBuild.Fail($"The Scene cannot show this asteroid field, because the [AsteroidBillboards] " +
                                    $"section of its file {file} has a count without start_dist, fade_dist_percent or " +
                                    "size. The engine needs these keys.", "file");
        if (Unloaded(session, items, parsed, word) is { } unloaded)
            return VolumeBuild.Fail(unloaded, "file");

        object? item;
        try
        {
            item = parsed is Universe.Nebula built ? items.GetNebula(system, built)
                : items.GetAsteroidField(system, (Universe.AsteroidField)parsed);
        }
        catch (Exception e)
        {
            return VolumeBuild.Fail($"The engine cannot build this {word} from the file {file}: {e.Message}", "file");
        }
        if (item == null)
            return VolumeBuild.Fail($"The engine cannot build this {word} from the file {file}.", "file");
        // The renderer loads the wall model of a hole by its file, so a wall model that does not exist would stop the
        // renderer.
        if (item is Nebula { ExclusionZones: { } holes } &&
            holes.FirstOrDefault(h => h.Shell != null && h.Shell.ModelFile == null) is { } wall)
            return VolumeBuild.Fail($"The Scene cannot show this nebula, because the wall model {wall.ShellPath} of the " +
                                    $"hole {wall.Zone?.Nickname} does not exist.", "file");
        return VolumeBuild.Of(item, source);
    }

    /// <summary>
    /// The W source of a volume section: the file that its <c>file</c> line names, and the text of that file in W.
    /// Null when the section names no file or the file does not exist. The values of a built item come only from this
    /// source, the zones of the system and the loaded game data. So the Scene builds a volume again only when its
    /// source or a zone of its lines changed.
    /// </summary>
    internal static VolumeSource? Source(EditSession session, SectionView view) =>
        SceneLines.LastText(view, "file") is { } file ? Source(session, file) : null;

    private static VolumeSource? Source(EditSession session, string file) =>
        session.DataPath(file) is { } path && session.VolumeFileText(path) is { } text
            ? new VolumeSource(file, path, text)
            : null;

    /// <summary>
    /// Why the loaded game data cannot build a parsed volume, or null when it can. The engine reads the shape files and
    /// the asteroids from the loaded data. The renderer stops on a shape file or a cube asteroid that the data does not
    /// have. W can have a shape file or an asteroid that the loaded data does not have yet. It shows after the save and
    /// the game data reload.
    /// </summary>
    private static string? Unloaded(EditSession session, GameItemDb items, Universe.ZoneReference parsed, string word)
    {
        foreach (var shapes in parsed.TexturePanels.Files)
        {
            if (items.VFS.FileExists(items.Ini.Freelancer.DataPath + shapes))
                continue;
            return session.DataPath(shapes) is { } path && session.Sections(path).Count > 0
                ? $"The Scene shows this {word} {SceneApplier.AfterReload}"
                : $"The Scene cannot show this {word}, because its shape file {shapes} does not exist.";
        }
        if (parsed is not Universe.AsteroidField { Cube.Cube: { } cube })
            return null;
        foreach (var asteroid in cube)
        {
            if (items.Asteroids.Get(asteroid.Name) is { ModelFile.ModelFile: not null })
                continue;
            var listed = session.Lists.List("asteroid")?.Find(asteroid.Name) != null ||
                         session.Lists.List("asteroid_mine")?.Find(asteroid.Name) != null;
            return listed && items.Asteroids.Get(asteroid.Name) == null
                ? $"The Scene shows this asteroid field {SceneApplier.AfterReload}"
                : $"The Scene cannot show this asteroid field, because the game data has no model of the asteroid " +
                  $"{asteroid.Name}.";
        }
        return null;
    }

    /// <summary>
    /// Copies the values of a built nebula into a scene nebula: each field. The scene nebula stays the object that the
    /// selection, the Hierarchy and the agent marks hold. The copy takes the lists of the built nebula and changes no
    /// list in place, because a scene clone shares lists with the game data.
    /// </summary>
    public static void CopyNebula(Nebula built, Nebula scene)
    {
        scene.SourceFile = built.SourceFile;
        scene.TexturePanels = built.TexturePanels;
        scene.Zone = built.Zone;
        scene.ExteriorFill = built.ExteriorFill;
        scene.ExteriorColor = built.ExteriorColor;
        scene.HasExteriorBits = built.HasExteriorBits;
        scene.ExteriorMinBits = built.ExteriorMinBits;
        scene.ExteriorMaxBits = built.ExteriorMaxBits;
        scene.ExteriorBitRadius = built.ExteriorBitRadius;
        scene.ExteriorBitRandomVariation = built.ExteriorBitRandomVariation;
        scene.ExteriorMoveBitPercent = built.ExteriorMoveBitPercent;
        scene.ExteriorCloudShapes = built.ExteriorCloudShapes;
        scene.FogEnabled = built.FogEnabled;
        scene.FogColor = built.FogColor;
        scene.FogRange = built.FogRange;
        scene.AmbientColor = built.AmbientColor;
        scene.DynamicLightning = built.DynamicLightning;
        scene.DynamicLightningDuration = built.DynamicLightningDuration;
        scene.DynamicLightningGap = built.DynamicLightningGap;
        scene.DynamicLightningColor = built.DynamicLightningColor;
        scene.BackgroundLightning = built.BackgroundLightning;
        scene.BackgroundLightningDuration = built.BackgroundLightningDuration;
        scene.BackgroundLightningGap = built.BackgroundLightningGap;
        scene.BackgroundLightningColor = built.BackgroundLightningColor;
        scene.CloudLightning = built.CloudLightning;
        scene.CloudLightningDuration = built.CloudLightningDuration;
        scene.CloudLightningGap = built.CloudLightningGap;
        scene.CloudLightningIntensity = built.CloudLightningIntensity;
        scene.CloudLightningColor = built.CloudLightningColor;
        scene.HasInteriorClouds = built.HasInteriorClouds;
        scene.InteriorCloudShapes = built.InteriorCloudShapes;
        scene.InteriorCloudColorA = built.InteriorCloudColorA;
        scene.InteriorCloudColorB = built.InteriorCloudColorB;
        scene.InteriorCloudRadius = built.InteriorCloudRadius;
        scene.InteriorCloudCount = built.InteriorCloudCount;
        scene.InteriorCloudMaxDistance = built.InteriorCloudMaxDistance;
        scene.InteriorCloudFadeDistance = built.InteriorCloudFadeDistance;
        scene.InteriorCloudMaxAlpha = built.InteriorCloudMaxAlpha;
        scene.InteriorCloudDrift = built.InteriorCloudDrift;
        scene.SunBurnthroughScale = built.SunBurnthroughScale;
        scene.SunBurnthroughIntensity = built.SunBurnthroughIntensity;
        scene.ExclusionZones = built.ExclusionZones;
    }

    /// <summary>
    /// Copies the values of a built asteroid field into a scene field: each field. The scene field stays the object
    /// that the selection, the Hierarchy and the agent marks hold. The copy takes the lists of the built field and
    /// changes no list in place, because a scene clone shares lists with the game data.
    /// </summary>
    public static void CopyField(AsteroidField built, AsteroidField scene)
    {
        scene.SourceFile = built.SourceFile;
        scene.TexturePanels = built.TexturePanels;
        scene.Zone = built.Zone;
        scene.DiffuseColor = built.DiffuseColor;
        scene.AmbientColor = built.AmbientColor;
        scene.AmbientIncrease = built.AmbientIncrease;
        scene.FillDist = built.FillDist;
        scene.EmptyCubeFrequency = built.EmptyCubeFrequency;
        scene.CubeSize = built.CubeSize;
        scene.CubeRotation = built.CubeRotation;
        scene.Cube = built.Cube;
        scene.BillboardCount = built.BillboardCount;
        scene.BillboardDistance = built.BillboardDistance;
        scene.BillboardFadePercentage = built.BillboardFadePercentage;
        scene.BillboardShape = built.BillboardShape;
        scene.BillboardSize = built.BillboardSize;
        scene.BillboardTint = built.BillboardTint;
        scene.Band = built.Band;
        scene.DynamicAsteroids = built.DynamicAsteroids;
        scene.ExclusionZones = built.ExclusionZones;
        scene.FieldLoot = built.FieldLoot;
        scene.LootZones = built.LootZones;
        scene.AllowMultipleMaterials = built.AllowMultipleMaterials;
        scene.Flags = built.Flags;
    }

    private static Diagnostic? FirstError(EditSession session, SectionRef section) =>
        session.Check(section).FirstOrDefault(p => p.Severity == DiagnosticSeverity.Error);
}

/// <summary>The result of <see cref="VolumeBuilder.Build"/>: the built item, or the reason why the Scene cannot show
/// the volume.</summary>
/// <param name="Item">The built <see cref="Nebula"/> or <see cref="AsteroidField"/>, or null.</param>
/// <param name="Problem">Why the builder built no item, or null.</param>
/// <param name="Key">The key of the volume section that the problem names, or null.</param>
public sealed record VolumeBuild(object? Item, string? Problem, string? Key)
{
    /// <summary>The W source that gave <see cref="Item"/>, or null when the builder built no item.</summary>
    internal VolumeSource? Source { get; private init; }

    internal static VolumeBuild Of(object item, VolumeSource source) => new(item, null, null) { Source = source };

    internal static VolumeBuild Fail(string problem, string? key) => new(null, problem, key);
}

/// <summary>The W source of a volume (see <see cref="VolumeBuilder.Source"/>).</summary>
/// <param name="File">The file as the <c>file</c> line of the volume section names it.</param>
/// <param name="Path">The install path of the file.</param>
/// <param name="Text">The text of the file in W (see <see cref="EditSession.VolumeFileText"/>).</param>
internal sealed record VolumeSource(string File, string Path, string Text);
