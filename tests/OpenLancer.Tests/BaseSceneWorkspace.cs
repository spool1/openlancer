using System.Collections.Generic;

namespace OpenLancer.Tests;

/// <summary>
/// The install of <see cref="BaseWorkspace"/> with the data of the base scene tests. The data is made up for the
/// tests. The set script of the shared bar has three spots and a camera that is no spot. <c>specific_npc.ini</c> has two characters.
/// The room cutscene has a character entity with the actor "juni". A mission script plays the space cutscene with
/// <c>Act_CallThorn</c>. The base game has a base scene file with a spot that the bar does not have. The active mod
/// "act" has the base scene file <see cref="ScenePath"/> when the test gives its text.
/// </summary>
internal static class BaseSceneWorkspace
{
    public const string SpecificNpcPath = @"DATA\MISSIONS\specific_npc.ini";

    /// <summary>The base scene file of the active mod.</summary>
    public const string ScenePath = @"DATA\MISSIONS\act\SCENES\ol_bar_talk.ini";

    /// <summary>The value of an <c>Act_AddRTC</c> line that names <see cref="ScenePath"/>.</summary>
    public const string SceneValue = @"MISSIONS\act\SCENES\ol_bar_talk.ini";

    /// <summary>A base scene file of the base game. Its <c>[Reserve]</c> has a spot that the bar does not have.</summary>
    public const string BaseScenePath = @"DATA\MISSIONS\OL\ol_bar_offer.ini";

    public const string CutscenePath = @"DATA\MISSIONS\OL\ol_bar_talk.thn";

    public const string SpaceCutscenePath = @"DATA\MISSIONS\OL\ol_space.thn";

    public const string MissionPath = @"DATA\MISSIONS\OL\ol.ini";

    /// <summary>The spots of the shared bar, in file order: the zs markers of its set script. Its camera
    /// <c>Camera_0</c> is no spot, because its name does not start with zs or zg. The second spot has a place: the
    /// position 1, 0, -2 and a turn of 90 degrees about Y. The other spots have no place, so they are at the origin.
    /// </summary>
    public static readonly string[] BarSpots = ["Zs/NPC/Bar/01/A/Stand", "Zs/NPC/Bar/02/A/Stand", "Zs/NPC/Bar/03/A/Sit"];

    /// <summary>A valid base scene of the active mod: one character with its own spot, and one character that takes
    /// the spot of the reserve.</summary>
    public const string Scene = """
        [CharacterEncounter]
        Location = Ol01_01_Base, Bar
        action = missions\ol\ol_bar_talk.thn
        autoplay = true
        [Reserve]
        spot = Zs/NPC/Bar/02/A/Stand
        [Char]
        npc = ol_juni
        actor = juni
        spot = Zs/NPC/Bar/01/A/Stand
        fidget = scripts\extras\ol_fidget.thn
        [Char]
        npc = ol_trent
        actor = trent
        """;

    /// <param name="modFiles">More files of the active mod by their install path, or null.</param>
    public static TestWorkspace Create(string? scene = Scene, Dictionary<string, string>? modFiles = null)
    {
        var files = new Dictionary<string, string>();
        if (scene != null)
            files[$@"files\{ScenePath}"] = scene;
        foreach (var (path, text) in modFiles ?? [])
            files[$@"files\{path}"] = text;
        var ws = BaseWorkspace.Create(files.Count == 0 ? null : files);
        ws.WriteBase(@"DATA\SCRIPTS\BASES\ol_bar_set.thn", """
            duration = 1
            entities = {
                { entity_name = "Zs/NPC/Bar/01/A/Stand", type = MARKER },
                { entity_name = "Zs/NPC/Bar/02/A/Stand", type = MARKER, spatialprops = { pos = { 1, 0, -2 }, orient = { { 0, 0, -1 }, { 0, 1, 0 }, { 1, 0, 0 } } } },
                { entity_name = "Zs/NPC/Bar/03/A/Sit", type = MARKER },
                { entity_name = "Camera_0", type = CAMERA }
            }
            events = {}
            """);
        ws.WriteBase(SpecificNpcPath, """
            [NPC]
            nickname = ol_juni
            base_appr = ol_costume
            individual_name = 1
            [NPC]
            nickname = ol_trent
            base_appr = ol_costume
            individual_name = 2
            """);
        ws.WriteBase(CutscenePath, """
            duration = 5
            entities = {
                { entity_name = "Juni", type = DEFORMABLE, template_name = "ol_costume", userprops = { Actor = "juni" } },
                { entity_name = "Trent", type = DEFORMABLE, template_name = "ol_costume", userprops = { Actor = "Trent" } },
                { entity_name = "Extra", type = COMPOUND, userprops = { Actor = "extra" } }
            }
            events = {}
            """);
        ws.WriteBase(SpaceCutscenePath, "duration = 1\nentities = {}\nevents = {}\n");
        ws.WriteBase(MissionPath, """
            [Mission]
            [Trigger]
            nickname = tr_space
            Act_CallThorn = missions\ol\ol_space.thn
            """);
        ws.WriteBase(BaseScenePath, """
            [CharacterEncounter]
            Location = Ol01_01_Base, Bar
            action = missions\ol\ol_bar_talk.thn
            [Reserve]
            spot = Zs/NPC/Bar/09/A/Stand
            spot = Zs/NPC/Bar/03/A/Sit
            [Char]
            npc = ol_juni
            actor = juni
            """);
        return ws;
    }
}
