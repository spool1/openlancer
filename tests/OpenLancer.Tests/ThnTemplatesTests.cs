using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using LibreLancer.Thn;
using OpenLancer.Data.Thn;
using Xunit;
using static OpenLancer.Tests.ThnScripts;

namespace OpenLancer.Tests;

/// <summary>
/// The new entities of <see cref="ThnTemplates.NewEntity"/> (milestone MCP1-4): the records of each type, the engine
/// reads each one, and the checks report only a DEFORMABLE without a costume and a COMPOUND with a template and no
/// category. The script of a new cutscene keeps its three entities.
/// </summary>
[Collection(nameof(CompilerCollection))]
public sealed class ThnTemplatesTests
{
    private const string Path = "new_entities.thn";

    /// <summary>The keys of the record of an entity, in order.</summary>
    private static string[] Keys(ThnTable entity) => [.. entity.Record.Select(f => f.Key)];

    /// <summary>
    /// A script with one new entity of each type gives a script that the engine reads. The checks without game data
    /// find no error, except where the entity needs more data: a DEFORMABLE without a template and without an Actor
    /// loads no costume, and a COMPOUND with a template needs a category.
    /// </summary>
    [Theory]
    [InlineData("CAMERA", null, null)]
    [InlineData("MARKER", null, null)]
    [InlineData("DEFORMABLE", "my_costume", null)]
    [InlineData("DEFORMABLE", null, "template_name")]
    [InlineData("COMPOUND", null, null)]
    [InlineData("COMPOUND", "my_prop", "userprops.category")]
    [InlineData("LIGHT", null, null)]
    [InlineData("SOUND", "my_sound", null)]
    [InlineData("PSYS", "my_effect", null)]
    [InlineData("MOTION_PATH", null, null)]
    [InlineData("MONITOR", null, null)]
    [InlineData("SCENE", null, null)]
    public void EachNewEntityGivesAScriptThatTheEngineReads(string type, string? template, string? error)
    {
        var placed = ThnTemplates.HasPlace(type);
        var entity = ThnTemplates.NewEntity(type, "my_entity", template, placed ? new Vector3(30, 10, 0) : null,
            placed ? Matrix4x4.CreateRotationY(MathF.PI / 2) : null);
        var globals = ThnTable.FromRecord(new ThnField(ThnScriptModel.DurationGlobal, new ThnNumber(10)),
            new ThnField(ThnScriptModel.EntitiesGlobal, ThnTable.FromList(entity)),
            new ThnField(ThnScriptModel.EventsGlobal, ThnTable.Empty));
        var text = ThnWriter.Write(globals);

        var script = new ThnScript(Encoding.ASCII.GetBytes(text), include => throw new FileNotFoundException(include), Path);
        var errors = ThnChecks.Errors(Path, Evaluate(text), Evaluator);

        var read = Assert.Single(script.Entities.Values);
        Assert.Equal("my_entity", read.Name);
        Assert.Equal(template ?? "", read.Template);
        if (placed)
            Assert.Equal(new Vector3(30, 10, 0), read.Position);
        if (error == null)
            Assert.Empty(errors);
        else
            Assert.Contains($"entity \"my_entity\", {error}: The key is missing.", Assert.Single(errors).Message);
    }

    /// <summary>Each type with a place gets the position and the rotation in <c>spatialprops</c>, and the origin
    /// without a turn by default. A CAMERA gets the lens of the camera of a new cutscene, a LIGHT a white directional
    /// light, and the SCENE a zero ambient. A MONITOR has only its name and its type.</summary>
    [Fact]
    public void EachTypeGetsTheRecordsThatTheEngineNeeds()
    {
        var rotation = Matrix4x4.CreateRotationX(0.25f);
        var camera = ThnTemplates.NewEntity("CAMERA", "cam", "", new Vector3(1, 2, 3), rotation);
        var marker = ThnTemplates.NewEntity("MARKER", "mark", null, null, null);
        var light = ThnTemplates.NewEntity("LIGHT", "lamp", null, null, null);
        var compound = ThnTemplates.NewEntity("COMPOUND", "box", "my_prop", null, null);

        Assert.Equal(["entity_name", "type", "spatialprops", "cameraprops"], Keys(camera));
        Assert.Equal(ThnPose.Vector(new Vector3(1, 2, 3)), ThnPose.PositionPath.ValueIn(ThnElementKind.Entity, camera));
        Assert.Equal(ThnPose.Orient(rotation), ThnPose.OrientPath.ValueIn(ThnElementKind.Entity, camera));
        var newCamera = ThnScriptModel.From(ThnTemplates.NewScript(), ThnElementId.Counter()).EntityNamed(ThnTemplates.NewCamera)!;
        Assert.Equal(newCamera.Table["cameraprops"], camera["cameraprops"]);
        Assert.Equal(ThnPose.Vector(Vector3.Zero), ThnPose.PositionPath.ValueIn(ThnElementKind.Entity, marker));
        Assert.Equal(ThnPose.Orient(Matrix4x4.Identity), ThnPose.OrientPath.ValueIn(ThnElementKind.Entity, marker));
        Assert.Equal(["entity_name", "type", "template_name", "spatialprops"], Keys(compound));
        Assert.Null(ThnElementPaths.Get(ThnElementKind.Entity, compound, new ThnPath("userprops.category")));
        Assert.Equal(["entity_name", "type", "spatialprops", "lightprops"], Keys(light));
        Assert.Equal(ThnWriter.Value(ThnTable.FromRecord(new ThnField("type", new ThnSymbol("L_DIRECT")),
                new ThnField("on", new ThnBool(true)), new ThnField("diffuse", ThnPose.Vector(Vector3.One)),
                new ThnField("direction", ThnPose.Vector(Vector3.UnitZ)), new ThnField("range", new ThnNumber(2000)),
                new ThnField("atten", ThnPose.Vector(new Vector3(1, 0, 0.000004f))))),
            ThnWriter.Value(light["lightprops"]!));
        Assert.Equal(["entity_name", "type"], Keys(ThnTemplates.NewEntity("MONITOR", "mon", null, null, null)));
        Assert.Equal(["entity_name", "type", "ambient"], Keys(ThnTemplates.NewEntity("SCENE", "Scene", null, null, null)));
    }

    /// <summary>The script of a new cutscene has the scene, the monitor and the camera of <see cref="ThnTemplates.NewEntity"/>,
    /// with the keys in the order of the template of the M8b design.</summary>
    [Fact]
    public void TheNewScriptHasTheSceneTheMonitorAndTheCamera()
    {
        var model = ThnScriptModel.From(ThnTemplates.NewScript(), ThnElementId.Counter());

        Assert.Equal([["entity_name", "type", "ambient"], ["entity_name", "type"],
            ["entity_name", "type", "spatialprops", "cameraprops"]], model.Entities.Select(e => Keys(e.Table)));
        Assert.Equal(ThnTemplates.NewEntity("CAMERA", ThnTemplates.NewCamera, null, null, null),
            model.EntityNamed(ThnTemplates.NewCamera)!.Table);
    }

    /// <summary>An unknown type, an empty name, a name or a template that a save cannot write, and a place for a type
    /// without a place throw.</summary>
    [Fact]
    public void NewEntityRefusesATypeANameAndAPlaceThatDoNotFit()
    {
        Assert.Contains("ROBOT is not an entity type", Assert.Throws<ArgumentException>(
            () => ThnTemplates.NewEntity("ROBOT", "r", null, null, null)).Message);
        Assert.Contains("cannot be empty", Assert.Throws<ArgumentException>(
            () => ThnTemplates.NewEntity("MARKER", "", null, null, null)).Message);
        Assert.Contains("U+00FC", Assert.Throws<ArgumentException>(
            () => ThnTemplates.NewEntity("MARKER", "m\xFC", null, null, null)).Message);
        Assert.Contains("U+0000", Assert.Throws<ArgumentException>(
            () => ThnTemplates.NewEntity("DEFORMABLE", "c", "costume\0", null, null)).Message);
        Assert.Contains(ThnTemplates.NoPlace("MONITOR"), Assert.Throws<ArgumentException>(
            () => ThnTemplates.NewEntity("MONITOR", "m", null, Vector3.Zero, null)).Message);
        Assert.False(ThnTemplates.HasPlace("SCENE"));
        Assert.True(ThnTemplates.HasPlace("MOTION_PATH"));
    }

    /// <summary>
    /// The space template has the scene, the monitor, the marker of the anchor and a camera with the space lens, and a
    /// cut to the camera at 0. The marker has the user property <c>main_object</c> as text, so the engine binds it. The
    /// script uses no name that only Librelancer defines, the checks find no error, and it is space kind.
    /// </summary>
    [Fact]
    public void TheSpaceScriptHasTheMonitorTheMarkerAndTheSpaceCamera()
    {
        var globals = ThnTemplates.NewSpaceScript(12);
        var text = ThnWriter.Write(globals);
        var model = ThnScriptModel.From(globals, ThnElementId.Counter());
        var script = new ThnScript(Encoding.ASCII.GetBytes(text), include => throw new FileNotFoundException(include), Path);

        Assert.Equal(12, model.Duration);
        Assert.Equal(["Scene", "Monitor", "Mk_main_object", "Camera_01"],
            model.Entities.Select(e => ThnScriptModel.NameOf(e.Table)));
        Assert.Equal(["SCENE", "MONITOR", "MARKER", "CAMERA"],
            model.Entities.Select(e => ((ThnSymbol)e.Table["type"]!).Name));
        var cut = Assert.Single(model.Events);
        Assert.Equal(ThnWriter.Value(ThnTemplates.NewEvent("SET_CAMERA", 0, "Monitor", "Camera_01")),
            ThnWriter.Value(cut.Table));
        var lens = (ThnTable)model.EntityNamed("Camera_01")!.Table["cameraprops"]!;
        Assert.Equal([35, 1.333f, 3, 250000], new[] { "fovh", "hvaspect", "nearplane", "farplane" }
            .Select(k => ((ThnNumber)lens[k]!).Value));
        var marker = model.EntityNamed(ThnTemplates.NewMainObject)!.Table;
        Assert.Equal(ThnPose.Vector(Vector3.Zero), ThnPose.PositionPath.ValueIn(ThnElementKind.Entity, marker));
        Assert.Equal(new ThnText("main_object"), ((ThnTable)marker["userprops"]!)["main_object"]);
        Assert.True(script.Entities[ThnTemplates.NewMainObject].MainObject);
        Assert.Empty(ThnRetailNames.Find(globals));
        Assert.Empty(ThnChecks.Errors(Path, globals, Evaluator));
        Assert.Equal(text, ThnWriter.Write(Evaluate(text)));
        Assert.Equal(ThnScriptKind.Space, ThnTemplates.KindOf(model, playsInSpace: false));
        Assert.Equal(ThnWriter.Write(ThnTemplates.NewSpaceScript(ThnTemplates.NewScriptDuration)),
            ThnWriter.Write(ThnTemplates.NewSpaceScript()));
    }

    /// <summary>A new CAMERA of a space script has the space lens of the game, which a space cutscene shows in the game
    /// and in the Cutscene view. The data project cannot read the engine type, so this test ties the two
    /// copies.</summary>
    [Fact]
    public void TheSpaceCameraHasTheSpaceLensOfTheGame()
    {
        var lens = (ThnTable)ThnTemplates.NewEntity("CAMERA", "cam", null, null, null, ThnScriptKind.Space)["cameraprops"]!;

        Assert.Equal([ThnLens.Space.FovH, ThnLens.Space.Znear, ThnLens.Space.Zfar],
            new[] { "fovh", "nearplane", "farplane" }.Select(k => ((ThnNumber)lens[k]!).Value));
    }

    /// <summary>A new CAMERA of a space script gets the lens of the camera of the space template. A new CAMERA of a room
    /// script keeps the lens of the room template.</summary>
    [Fact]
    public void NewEntityGivesTheSpaceLensInASpaceScript()
    {
        var space = ThnScriptModel.From(ThnTemplates.NewSpaceScript(), ThnElementId.Counter());
        var room = ThnScriptModel.From(ThnTemplates.NewScript(), ThnElementId.Counter());

        var spaceCamera = ThnTemplates.NewEntity("CAMERA", "cam", null, null, null, ThnScriptKind.Space);
        var roomCamera = ThnTemplates.NewEntity("CAMERA", "cam", null, null, null, ThnScriptKind.Room);

        Assert.Equal(space.EntityNamed(ThnTemplates.NewCamera)!.Table["cameraprops"], spaceCamera["cameraprops"]);
        Assert.Equal(room.EntityNamed(ThnTemplates.NewCamera)!.Table["cameraprops"], roomCamera["cameraprops"]);
        Assert.NotEqual(spaceCamera["cameraprops"], roomCamera["cameraprops"]);
        Assert.Equal(ThnTemplates.NewEntity("MARKER", "m", null, null, null),
            ThnTemplates.NewEntity("MARKER", "m", null, null, null, ThnScriptKind.Space));
    }

    /// <summary>A script is space kind when an entity of each type has the user property <c>main_object</c> in any
    /// letter case, or when a mission line plays it in space. Else it is room kind, also when no script is
    /// read.</summary>
    [Fact]
    public void TheKindOfAScriptComesFromTheMainObjectAndTheLines()
    {
        static ThnScriptModel With(string type, string key)
        {
            var entity = ThnTemplates.NewEntity(type, "e", null, null, null);
            entity = ThnTable.FromRecord([.. entity.Record,
                new ThnField("userprops", ThnTable.FromRecord(new ThnField(key, new ThnText("x"))))]);
            return ThnScriptModel.From(ThnTable.FromRecord(new ThnField(ThnScriptModel.DurationGlobal, new ThnNumber(1)),
                new ThnField(ThnScriptModel.EntitiesGlobal, ThnTable.FromList(entity)),
                new ThnField(ThnScriptModel.EventsGlobal, ThnTable.Empty)), ThnElementId.Counter());
        }

        var room = ThnScriptModel.From(ThnTemplates.NewScript(), ThnElementId.Counter());

        Assert.Equal(ThnScriptKind.Room, ThnTemplates.KindOf(room, false));
        Assert.Equal(ThnScriptKind.Space, ThnTemplates.KindOf(room, true));
        Assert.Equal(ThnScriptKind.Room, ThnTemplates.KindOf(null, false));
        Assert.Equal(ThnScriptKind.Space, ThnTemplates.KindOf(null, true));
        Assert.Equal(ThnScriptKind.Space, ThnTemplates.KindOf(With("MARKER", "Main_Object"), false));
        Assert.Equal(ThnScriptKind.Space, ThnTemplates.KindOf(With("CAMERA", "main_object"), false));
        Assert.Equal(ThnScriptKind.Room, ThnTemplates.KindOf(With("MARKER", "category"), false));
    }
}
