using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Assets;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Editing.Universe;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Missions.Run;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// The agent tool table (section 5.3 of the MCP1 design): one row for each tool, in the fixed order of
/// <c>tools/list</c>. Both hosts serve this table, so a tool behaves the same in both (decision D700). A tool that waits
/// for another milestone is not in the table of this build (section 7.9).
/// </summary>
/// <remarks>This build has the query tools of section 7.1 (milestone MCP1-1a) and the dry run query of M6c-1. It also
/// has the edit tools of sections 7.2, 7.3 and 7.6 and the play tools of section 7.6 (milestone MCP1-2), the view
/// tools of section 7.7 (milestone MCP1-1b), and the mission edit tools, the start plan query, the mission play and the
/// live trace of section 7.4 (milestone MCP1-3), and the cutscene tools of section 7.5 (milestone MCP1-4). The order of
/// the rows follows the sections of the design, so a later part puts its tools at the place of its section. The view
/// tools are tools of the editor host.</remarks>
public static class AgentTools
{
    private static readonly ToolParam Cursor = new TextParam("cursor", false, null, null);
    private static readonly ToolParam Limit = new WholeParam("limit", 1);
    private static readonly ToolParam TextFilter = new TextParam("text", false, null, null);
    private static readonly ToolParam Width = new WholeParam("width", ViewTools.MinSide, ViewTools.DefaultWidth);
    private static readonly ToolParam Height = new WholeParam("height", ViewTools.MinSide, ViewTools.DefaultHeight);

    /// <summary>The members of an end of <c>connection_create</c>.</summary>
    private static readonly IReadOnlyList<ToolParam> PairEnd =
    [
        new TextParam("system", true, null, null),
        new TextParam("object", false, null, null),
        new PointParam("position", false, BuilderTools.MaxCoordinate),
        new PointParam("rotation", false),
        new TextParam("nickname", false, null, null),
        new TextParam("name", false, null, null, SceneEditTools.MaxName),
    ];

    /// <summary>The members of the dock object of <c>base_create</c>.</summary>
    private static readonly IReadOnlyList<ToolParam> DockObject =
    [
        new TextParam("archetype", false, null, null),
        new PointParam("position", false, BuilderTools.MaxCoordinate),
        new PointParam("rotation", false),
        new TextParam("nickname", false, null, null),
        new FieldsParam("fields", false),
        new TextParam("planet", false, null, null),
        new GroupParam("ring", [
            new TextParam("archetype", false, null, null),
            new PointParam("position", false, BuilderTools.MaxCoordinate),
            new PointParam("rotation", false),
        ]),
    ];

    /// <summary>The members of a row of <c>goods</c> of <c>base_set_market</c>.</summary>
    private static readonly IReadOnlyList<ToolParam> MarketGoodRow =
    [
        new TextParam("good", true, null, null),
        new TextParam("transaction", false, BaseTools.Transactions, null),
        new NumberParam("price_multiplier", false, 0),
        new WholeParam("min_stock", 0),
        new WholeParam("max_stock", 0),
        new WholeParam("rank", 0),
        new NumberParam("reputation", false, -1, 1),
    ];

    /// <summary>The members of a row of <c>add</c> of <c>base_set_characters</c>.</summary>
    private static readonly IReadOnlyList<ToolParam> CharacterAddRow =
    [
        new TextParam("role", true, BaseTools.Roles, null),
        new TextParam("room", true, null, null),
        new TextParam("faction", false, null, null),
        new TextParam("look_from", false, null, null),
        new TextParam("head", false, null, null),
        new TextParam("body", false, null, null),
        new TextParam("accessory", false, null, null),
        new TextParam("voice", false, null, null),
        new TextParam("name", false, null, null, BaseTools.MaxName),
    ];

    /// <summary>The members of a row of <c>add</c> of <c>base_set_rooms</c>.</summary>
    private static readonly IReadOnlyList<ToolParam> RoomAddRow =
    [
        new TextParam("room", true, null, null),
        new TextParam("from", true, null, null),
    ];

    /// <summary>The tools in the order of <c>tools/list</c>.</summary>
    public static IReadOnlyList<StudioTool> All { get; } =
    [
        Query("studio_status", ToolGroup.Studio, ToolInput.None, typeof(StudioStatus), StatusQueries.Status,
            runsDuringLoad: true),
        Query("list_systems", ToolGroup.Scene, new ToolInput(TextFilter, Cursor, Limit), typeof(Page<SystemRow>),
            SceneQueries.ListSystems),
        Query("get_system", ToolGroup.Scene, new ToolInput(Text("system", true)), typeof(SystemView), SceneQueries.GetSystem),
        Query("list_bases", ToolGroup.Scene, new ToolInput(
                Text("system"),
                TextFilter,
                new TextListParam("has_rooms", false),
                new TextParam("kind", false, BaseTools.Kinds, null),
                new FlagParam("active_mod_only"),
                Cursor, Limit),
            typeof(Page<BaseRow>), BaseTools.ListBases),
        Query("get_base", ToolGroup.Scene, new ToolInput(Text("base", true)), typeof(BaseDetailView), BaseTools.GetBase),
        Query("list_items", ToolGroup.Scene, new ToolInput(
                Text("system", true),
                new ChoicesParam("kinds", Names<SceneItemKind>()),
                new ChoicesParam("object_kinds", Names<SceneObjectKind>()),
                TextFilter,
                new GroupParam("near", [new PointParam("point", true), new NumberParam("radius", true, 0)]),
                new PointParam("contains", false),
                new TextParam("origin", false, Names<ValueOrigin>(), null),
                Cursor, Limit),
            typeof(Page<SceneItemRow>), SceneQueries.ListItems),
        Query("get_item", ToolGroup.Studio,
            new ToolInput(Text("ref", true), new FlagParam("include_raw"), new FlagParam("include_used_by")),
            typeof(ItemView), ItemQueries.GetItem),
        Query("find_references", ToolGroup.Studio, new ToolInput(Text("ref"), Text("name"), Cursor, Limit),
            typeof(ReferencesView), ItemQueries.FindReferences),
        Query("list_values", ToolGroup.Studio, new ToolInput(
                new TextParam("list", true,
                    ListRules.Retail.Lists.Keys.Concat(BaseView.PartLists).Distinct().Order(StringComparer.Ordinal).ToList(), null),
                TextFilter, Text("system"), Text("script"), Text("base"), Text("file"), Cursor, Limit),
            typeof(Page<ValueRow>), ItemQueries.ListValues),
        Query("search_assets", ToolGroup.Scene, new ToolInput(
                new TextParam("kind", false, Names<AssetKind>(), null),
                Text("category"), TextFilter, Cursor, Limit),
            typeof(Page<AssetItemRow>), ItemQueries.SearchAssets),
        Query("list_prop_groups", ToolGroup.Scene, new ToolInput(TextFilter), typeof(PropGroupsView),
            ItemQueries.ListPropGroups),
        Query("list_missions", ToolGroup.Missions, new ToolInput(new FlagParam("order")), typeof(MissionsView),
            MissionQueryTools.ListMissions),
        Query("get_mission", ToolGroup.Missions, new ToolInput(
                Text("script", true),
                new TextParam("level", false, ["summary", "triggers"], "summary"),
                new FlagParam("include_lines"),
                Cursor, Limit),
            typeof(MissionView), MissionQueryTools.GetMission),
        Query("get_trigger", ToolGroup.Missions, new ToolInput(Text("ref", true), new FlagParam("include_lines")),
            typeof(MissionTriggerView), MissionQueryTools.GetTrigger),
        Query("describe_mission_name", ToolGroup.Missions, new ToolInput(Text("key", true)),
            typeof(MissionPaletteName), MissionQueryTools.DescribeMissionName),
        Query("mission_dry_run", ToolGroup.Missions, new ToolInput(
                Text("script", true),
                new ObjectsParam("inputs", true, RunJson.KindNames, MissionQueryTools.DryRunFields),
                new TextParam("timer_bound", false, ["shortest", "longest"], "shortest"),
                new WholeParam("since_step", 0, 0)),
            typeof(DryRunView), MissionQueryTools.DryRun),
        Query("list_cutscenes", ToolGroup.Cutscenes,
            new ToolInput(new TextParam("category", false, Names<CutsceneFolder>(), null), Text("system"), TextFilter, Cursor,
                Limit),
            typeof(Page<CutsceneRow>), CutsceneQueries.ListCutscenes),
        Query("get_cutscene", ToolGroup.Cutscenes, new ToolInput(Text("ref", true), Cursor, Limit), typeof(CutsceneView),
            CutsceneQueries.GetCutscene),
        Query("get_space_context", ToolGroup.Cutscenes, new ToolInput(
                Text("cutscene"), Text("script"), Text("system"), Text("anchor"),
                new WholeParam("use", 0, 0),
                new NumberParam("radius", false, 0, fallback: SpaceContextQueries.DefaultRadius)),
            typeof(SpaceContextView), SpaceContextQueries.GetSpaceContext),
        Query("list_audio_files", ToolGroup.Missions, new ToolInput(TextFilter, Cursor, Limit), typeof(AudioFilesView),
            AudioTools.ListAudioFiles),
        Query("list_voices", ToolGroup.Missions, new ToolInput(
                TextFilter,
                new TextParam("origin", false, ["all", "base", "mod"], "all"),
                new FlagParam("problems_only"),
                Cursor, Limit),
            typeof(Page<VoiceRow>), VoiceTools.ListVoices),
        Query("get_voice", ToolGroup.Missions, new ToolInput(Text("voice", true), TextFilter, Cursor, Limit),
            typeof(VoiceView), VoiceTools.GetVoice),
        Query("get_raw_ini", ToolGroup.Studio, new ToolInput(Text("ref"), Text("file")), typeof(RawIniView),
            ItemQueries.GetRawIni),
        Query("check", ToolGroup.Studio, new ToolInput(
                new TextParam("scope", false, Names<CheckScope>().Where(s => s != "target").ToList(), "all"),
                Text("ref"),
                new TextParam("target", false, ["vanilla-1.1", "hde-0.7.1"], null),
                new FlagParam("include_base_game"),
                Cursor, Limit),
            typeof(CheckView), CheckQueries.Check),
        Query("get_console", ToolGroup.Studio, new ToolInput(
                Text("source"),
                new TextParam("severity", false, Names<AgentSeverity>(), "info"),
                new FlagParam("include_base_game"),
                new WholeParam("since", 0),
                Limit),
            typeof(ConsoleView), CheckQueries.Console, ToolHosts.Editor),
        Item("set_fields", ToolHints.ChangingIdempotent,
            EditTools.Input(true, Text("ref", true), new FieldsParam("fields", true), Text("expect_type"),
                new NumberParam("expect_time", false, double.NegativeInfinity)),
            ItemEditTools.SetFields),
        Item("set_text", ToolHints.Changing, EditTools.Input(false,
                Text("ref", true), Text("field", true), new TextParam("text", true, null, null, ItemEditTools.MaxText)),
            ItemEditTools.SetText),
        Item("rename_item", ToolHints.Changing, EditTools.Input(true, Text("ref", true), Text("new_name", true)),
            ItemEditTools.RenameItem),
        Item("delete_items", ToolHints.Changing, EditTools.Input(true, new TextListParam("refs", true),
                new RowsParam("expect_events", false, CutsceneEditTools.EventRow)),
            ItemEditTools.DeleteItems),
        Item("duplicate_items", ToolHints.Adding, EditTools.Input(false,
                new TextListParam("refs", true),
                new PointParam("offset", false),
                new NumberParam("time_offset", false, double.NegativeInfinity),
                new RowsParam("expect_events", false, CutsceneEditTools.EventRow),
                new TextParam("volume_files", false, VolumeTools.CopyModes, VolumeTools.CopyModes[0])),
            ItemEditTools.DuplicateItems),
        Edit("scene_create_object", ToolHints.Adding, EditTools.Input(false,
                Text("system", true),
                new TextParam("template", true, SceneEditTools.ObjectTemplates, null),
                Text("archetype", true),
                new PointParam("position", true),
                new PointParam("rotation", false),
                Text("nickname"),
                new TextParam("name", false, null, null, SceneEditTools.MaxName),
                Text("parent"),
                Text("base"),
                new FieldsParam("fields", false)),
            SceneEditTools.CreateObject, ToolGroup.Scene),
        Edit("scene_create_zone", ToolHints.Adding, EditTools.Input(false,
                Text("system", true),
                new TextParam("shape", false, SceneEditTools.Shapes, SceneEditTools.Shapes[0]),
                new PointParam("position", true),
                new NumbersParam("size", false, 1, 3),
                new PointParam("rotation", false),
                Text("nickname"),
                new FieldsParam("fields", false)),
            SceneEditTools.CreateZone, ToolGroup.Scene),
        Edit("scene_create_light", ToolHints.Adding, EditTools.Input(false,
                Text("system", true), new PointParam("position", true), Text("nickname"), new FieldsParam("fields", false)),
            SceneEditTools.CreateLight, ToolGroup.Scene),
        Edit("scene_spawn_asset", ToolHints.Adding, EditTools.Input(false,
                Text("system", true), Text("asset", true), new PointParam("position", true), Text("parent"), Text("base")),
            SceneEditTools.SpawnAsset, ToolGroup.Scene),
        Edit("scene_transform", ToolHints.Changing, EditTools.Input(false,
                new RowsParam("moves", true, [
                    Text("ref", true),
                    new PointParam("position", false),
                    new PointParam("rotation", false),
                    new NumbersParam("size", false, 1, 3),
                ]),
                new TextParam("mode", false, SceneEditTools.Modes, SceneEditTools.Modes[0])),
            SceneEditTools.Transform, ToolGroup.Scene),
        Edit("scene_set_component", ToolHints.Changing, EditTools.Input(false,
                Text("ref", true),
                new TextParam("component", true,
                    SceneEditTools.Components.Select(c => Snake(c.ToString())).ToList(), null),
                new TextParam("action", true, SceneEditTools.Actions, null),
                Text("value")),
            SceneEditTools.SetComponent, ToolGroup.Scene),
        Edit("scene_place_wreck", ToolHints.Adding, EditTools.Input(false,
                Text("system", true),
                new PointParam("position", true, BuilderTools.MaxCoordinate),
                new PointParam("rotation", false),
                Text("archetype", true),
                Text("ship_archetype", true),
                new RowsParam("loot", false, BuilderTools.CargoRow),
                new RowsParam("equipment", false, BuilderTools.EquipmentRow),
                Text("nickname"),
                new TextParam("name", false, null, null, SceneEditTools.MaxName)),
            BuilderTools.PlaceWreck, ToolGroup.Scene),
        Edit("scene_place_patrol_route", ToolHints.Adding, EditTools.Input(false,
            [
                Text("system", true),
                Text("name", true),
                new TextParam("usage", false, BuilderTools.Usages, BuilderTools.Usages[0]),
                new PointsParam("points", true, 2, BuilderTools.MaxCoordinate),
                new NumberParam("radius", false, 1),
                .. BuilderTools.EncounterBlock(false),
                new FieldsParam("fields", false),
            ]),
            BuilderTools.PlaceRoute, ToolGroup.Scene),
        Edit("scene_set_encounters", ToolHints.Changing,
            EditTools.Input(false, [Text("zone", true), .. BuilderTools.EncounterBlock(true)]),
            BuilderTools.SetEncounters, ToolGroup.Scene),
        // A call can give a zone of the system the new item, a name and a nav map look.
        Edit("scene_create_volume", ToolHints.Changing, EditTools.Input(false,
                Text("system", true),
                new TextParam("kind", true, VolumeTools.Kinds, null),
                Text("template", true),
                new TextParam("file", false, VolumeTools.FileModes, VolumeTools.FileModes[0]),
                new TextParam("file_name", false, null, null, pattern: VolumePlans.FileNamePattern),
                Text("zone"),
                new TextParam("shape", false, VolumeTools.Shapes, null),
                new PointParam("position", false, BuilderTools.MaxCoordinate),
                new NumbersParam("size", false, 1, 3),
                new PointParam("rotation", false),
                Text("nickname"),
                new TextParam("name", false, null, null, SceneEditTools.MaxName),
                new TextParam("info", false, null, null, ItemEditTools.MaxText),
                new TextParam("map_look", false, VolumeTools.Looks, null),
                new FieldsParam("fields", false)),
            VolumeTools.Create, ToolGroup.Scene, typeof(VolumeEditResult)),
        // A second call finds the own file of the item, so it changes nothing.
        Edit("scene_make_volume_unique", ToolHints.ChangingIdempotent, EditTools.Input(false,
                Text("ref", true), new TextParam("file_name", false, null, null, pattern: VolumePlans.FileNamePattern)),
            VolumeTools.MakeUnique, ToolGroup.Scene, typeof(VolumeEditResult)),
        // A call with a new zone adds a zone each time. A call can change the bits of an existing zone.
        Edit("scene_cut_hole", ToolHints.Changing, EditTools.Input(true,
            [
                new TextListParam("refs", true),
                Text("zone"),
                Text("around"),
                new PointParam("position", false, BuilderTools.MaxCoordinate),
                new TextParam("shape", false, VolumeTools.Shapes, null),
                new NumbersParam("size", false, 1, 3),
                new PointParam("rotation", false),
                Text("nickname"),
                .. VolumeTools.HoleValueInputs,
            ]),
            VolumeTools.CutHole, ToolGroup.Scene, typeof(VolumeChangeResult)),
        // The values are absolute values, so a second call changes nothing.
        Edit("scene_set_hole", ToolHints.ChangingIdempotent, EditTools.Input(true,
            [
                Text("ref", true),
                Text("zone", true),
                new TextParam("action", false, VolumeTools.Actions, VolumeTools.Actions[0]),
                .. VolumeTools.HoleValueInputs,
                new ChoicesParam("clear", VolumeTools.HoleValueNames),
            ]),
            VolumeTools.SetHole, ToolGroup.Scene, typeof(VolumeChangeResult)),
        // The values are absolute values, so a second call changes nothing.
        Edit("scene_set_volume_section", ToolHints.ChangingIdempotent, EditTools.Input(true,
                Text("ref", true),
                new TextParam("section", true, VolumeTools.SectionIds, null),
                new WholeParam("index", 0, 0),
                new TextParam("action", false, VolumeTools.Actions, VolumeTools.Actions[0]),
                new FieldsParam("fields", false),
                new RowsParam("shapes", false, VolumeTools.ShapeRow, 0),
                new TextListParam("files", false, 0),
                new FlagParam("map_color", true)),
            VolumeTools.SetSection, ToolGroup.Scene, typeof(VolumeChangeResult)),
        // The rows replace the asteroids, so a second call changes nothing.
        Edit("scene_set_field_asteroids", ToolHints.ChangingIdempotent, EditTools.Input(true,
                Text("ref", true),
                new RowsParam("cube", false, VolumeTools.CubeRow, 0),
                new RowsParam("dynamic", false, VolumeTools.MovingRow, 0)),
            VolumeTools.SetAsteroids, ToolGroup.Scene, typeof(VolumeChangeResult)),
        // The rows replace the loot, so a second call changes nothing.
        Edit("scene_set_field_loot", ToolHints.ChangingIdempotent, EditTools.Input(true,
                Text("ref", true), new RowsParam("loot", true, VolumeTools.LootRow, 0)),
            VolumeTools.SetLoot, ToolGroup.Scene, typeof(VolumeChangeResult)),
        // The look and the color are absolute values. The tool changes only the system file, so it does not ask.
        Edit("scene_set_map_look", ToolHints.ChangingIdempotent, EditTools.Input(false,
                Text("ref", true),
                new TextParam("look", false, VolumeTools.MapLooks, null),
                new NumbersParam("color", false, 3, 3, minimum: 0, maximum: 255)),
            VolumeTools.SetMapLook, ToolGroup.Scene),
        Edit("scene_delete_volume_file", ToolHints.Changing, EditTools.Input(false, Text("file", true)),
            VolumeTools.DeleteFile, ToolGroup.Scene, typeof(VolumeEditResult)),
        Edit("system_create", ToolHints.Adding, EditTools.Input(false,
                new TextParam("nickname", true, null, null, pattern: SystemPlans.NicknamePattern),
                new TextParam("name", true, null, null, SceneEditTools.MaxName),
                new TextParam("infocard", false, null, null, ItemEditTools.MaxText),
                Text("like", true),
                new NumbersParam("map_pos", true, 2, 2, whole: true),
                new NumberParam("nav_map_scale", false, 0),
                new FlagParam("on_map_at_start"),
                new ChoicesParam("copy", UniverseTools.Parts),
                Text("local_faction"),
                new GroupParam("sun", [Text("archetype"), Text("star"), new TextParam("name", false, null, null, SceneEditTools.MaxName)])),
            UniverseTools.SystemCreate, ToolGroup.Scene, typeof(SystemEditResult)),
        // A call can change an existing end and remove a lock line that names a new end.
        Edit("connection_create", ToolHints.Changing, EditTools.Input(false,
                new TextParam("kind", true, UniverseTools.PairKinds, null),
                new GroupParam("from", PairEnd, required: true),
                new GroupParam("to", PairEnd, required: true),
                Text("like"),
                Text("archetype"),
                Text("faction"),
                Text("loadout"),
                Text("pilot"),
                new TextParam("locked", false, UniverseTools.Locks, "none"),
                new FlagParam("traffic_zone", true)),
            UniverseTools.ConnectionCreate, ToolGroup.Scene, typeof(ConnectionEditResult)),
        // The locks are absolute values, so a second call changes nothing.
        Edit("connection_set_lock", ToolHints.ChangingIdempotent, EditTools.Input(false,
                Text("object", true), new TextParam("locked", true, UniverseTools.Locks, null), new FlagParam("pair", true)),
            UniverseTools.ConnectionSetLock, ToolGroup.Scene, typeof(LockEditResult)),
        Edit("trade_lane_create", ToolHints.Adding, EditTools.Input(false,
                Text("system", true),
                new PointParam("start", false, BuilderTools.MaxCoordinate),
                new PointParam("end", false, BuilderTools.MaxCoordinate),
                Text("start_near"),
                Text("end_near"),
                new TextParam("start_name", false, null, null, SceneEditTools.MaxName),
                new TextParam("end_name", false, null, null, SceneEditTools.MaxName),
                new WholeParam("rings", LanePlans.MinRings),
                Text("like"),
                Text("faction"),
                new FlagParam("zone", true),
                Text("nickname")),
            LaneTools.Create, ToolGroup.Scene, typeof(LaneEditResult)),
        // An insert changes the links of the neighbors.
        Edit("trade_lane_insert_ring", ToolHints.Changing, EditTools.Input(false,
                Text("after"),
                Text("before"),
                new PointParam("position", false, BuilderTools.MaxCoordinate),
                Text("nickname")),
            LaneTools.InsertRing, ToolGroup.Scene, typeof(LaneEditResult)),
        // A second repair finds good links, so it changes nothing.
        Edit("trade_lane_repair", ToolHints.ChangingIdempotent, EditTools.Input(false, Text("ring", true)),
            LaneTools.Repair, ToolGroup.Scene, typeof(LaneEditResult)),
        Edit("trade_lane_delete", ToolHints.Changing, EditTools.Input(true, Text("ring", true)), LaneTools.Delete,
            ToolGroup.Scene),
        Query("get_universe", ToolGroup.Scene, new ToolInput(Text("system"), Cursor, Limit), typeof(UniverseView),
            UniverseQueries.GetUniverse),
        Query("get_route", ToolGroup.Scene, new ToolInput(
                Text("from", true), Text("to"), new TextParam("kind", false, UniverseQueries.RouteKinds, "all")),
            typeof(RouteView), UniverseQueries.GetRoute),
        Query("get_trade_lane", ToolGroup.Scene, new ToolInput(Text("ring", true)), typeof(LaneView), LaneTools.GetTradeLane),
        Edit("prop_group_place", ToolHints.Adding, EditTools.Input(false,
                Text("group", true), Text("system", true), new PointParam("anchor", true), Text("parent"),
                new FlagParam("leave_out_error_lines")),
            SceneEditTools.PlaceGroup, ToolGroup.Scene),
        AssetWrite("prop_group_save", ToolHints.Adding,
            PropGroupTools.Input(new TextListParam("refs", true), Text("nickname"), Text("name")), PropGroupTools.Save),
        AssetWrite("prop_group_rename", ToolHints.Changing,
            PropGroupTools.Input(Text("group", true), Text("nickname", true)), PropGroupTools.Rename),
        AssetWrite("prop_group_delete", ToolHints.Changing, PropGroupTools.Input(Text("group", true)),
            PropGroupTools.Delete),
        Edit("create_loadout", ToolHints.Adding, EditTools.Input(false,
                Text("nickname", true),
                Text("archetype", true),
                new RowsParam("equipment", false, BuilderTools.EquipmentRow),
                new RowsParam("cargo", false, BuilderTools.CargoRow)),
            BuilderTools.CreateLoadout),
        Edit("create_from_template", ToolHints.Adding, EditTools.Input(false,
                new TextParam("kind", true, DataEditTools.TemplateKinds, null),
                Text("template", true),
                Text("nickname", true)),
            DataEditTools.CreateFromTemplate),
        // A call can give an existing planet the base and its name.
        Edit("base_create", ToolHints.Changing, EditTools.Input(false,
                new TextParam("nickname", true, null, null, pattern: BasePlans.NicknamePattern),
                Text("system", true),
                Text("template", true),
                new TextParam("name", true, null, null, BaseTools.MaxName),
                new TextParam("info", false, null, null, BaseTools.MaxInfo),
                new TextListParam("rooms", false),
                Text("start_room"),
                new TextParam("characters", false, BaseTools.CharacterCopies, BaseTools.CharacterCopies[0]),
                Text("local_faction"),
                new TextParam("market", false, null, BaseTools.MarketTemplate),
                new GroupParam("dock_object", DockObject)),
            BaseTools.Create, ToolGroup.Scene, typeof(BaseEditResult)),
        Edit("base_set_market", ToolHints.Changing, EditTools.Input(false,
                Text("base", true),
                Text("copy_from"),
                new FlagParam("replace"),
                new GroupParam("price_scale", [
                    new NumberParam("factor", true, 0),
                    new TextParam("category", false, BaseTools.PriceCategories, null),
                ]),
                new RowsParam("goods", false, MarketGoodRow),
                new TextListParam("remove", false)),
            BaseTools.SetMarket, ToolGroup.Scene),
        Edit("base_set_characters", ToolHints.Changing, EditTools.Input(false,
                Text("base", true),
                new RowsParam("add", false, CharacterAddRow),
                new TextListParam("remove", false),
                Text("local_faction")),
            BaseTools.SetCharacters, ToolGroup.Scene),
        Edit("base_set_rooms", ToolHints.Changing, EditTools.Input(false,
                Text("base", true),
                new RowsParam("add", false, RoomAddRow),
                new TextListParam("remove", false),
                Text("start_room")),
            BaseTools.SetRooms, ToolGroup.Scene),
        Mission("mission_edit", ToolHints.Changing, MissionEditTools.EditInput, MissionEditTools.Edit),
        Mission("mission_add_trigger", ToolHints.Adding, MissionEditTools.AddTriggerInput, MissionEditTools.NewTrigger),
        Mission("mission_set_condition", ToolHints.Changing, MissionEditTools.SetConditionInput,
            MissionEditTools.ChangeCondition),
        Mission("mission_add_action", ToolHints.Adding, MissionEditTools.AddActionInput, MissionEditTools.NewAction),
        Mission("mission_set_action", ToolHints.Changing, MissionEditTools.SetActionInput, MissionEditTools.SetActionValues),
        Mission("mission_move_action", ToolHints.Changing, MissionEditTools.MoveActionInput, MissionEditTools.MoveAction),
        Mission("mission_link_triggers", ToolHints.Changing, MissionEditTools.LinkTriggersInput, MissionEditTools.Link),
        Mission("mission_insert_trigger", ToolHints.Changing, MissionEditTools.InsertTriggerInput,
            MissionEditTools.InsertTrigger),
        Mission("mission_add_item", ToolHints.Adding, MissionEditTools.AddItemInput, MissionEditTools.NewItem),
        Mission("mission_place_prefab", ToolHints.Adding, MissionEditTools.PlacePrefabInput, MissionEditTools.PlacePrefab),
        // The start line of after changes a trigger only by an added line, as mission_add_action does.
        Edit("mission_add_space_cutscene", ToolHints.Adding, MissionEditTools.AddSpaceCutsceneInput,
            MissionEditTools.AddSpaceCutscene, ToolGroup.Missions, typeof(SpaceCutsceneLinkResult)),
        Mission("mission_set_link", ToolHints.Changing, MissionEditTools.SetLinkInput, MissionEditTools.SetLink),
        Edit("voice_create", ToolHints.Adding, VoiceEditTools.CreateVoiceInput, VoiceEditTools.CreateVoice,
            ToolGroup.Missions, typeof(VoiceEditResult)),
        Edit("voice_add_line", ToolHints.Adding, VoiceEditTools.AddLineInput, VoiceEditTools.AddLine, ToolGroup.Missions,
            typeof(VoiceEditResult)),
        // The values are absolute, so a second call gives no_change.
        Edit("voice_set_line", ToolHints.ChangingIdempotent, VoiceEditTools.SetLineInput, VoiceEditTools.SetLine,
            ToolGroup.Missions, typeof(VoiceEditResult)),
        // The Act_AddRTC line runs as a mission command, so the result gives its inverse.
        Edit("base_scene_create", ToolHints.Adding, BaseSceneTools.CreateInput, BaseSceneTools.Create, ToolGroup.Missions,
            typeof(EditToolResult)),
        Query("mission_start_plan", ToolGroup.Missions, MissionQueryTools.StartInput, typeof(StartPlanResult),
            MissionQueryTools.StartPlan),
        PlayTool("mission_play", ToolHints.Changing, MissionQueryTools.StartInput, typeof(MissionPlayView),
            PlayTools.MissionPlay),
        Query("mission_play_trace", ToolGroup.Missions,
            new ToolInput(new WholeParam("play", 0, 0), new WholeParam("since", 0, 0), Limit),
            typeof(MissionTraceView), PlayTools.MissionTrace, ToolHosts.Editor),
        // The tail waits for the delay, then for the image.
        PlayTool("play_capture", ToolHints.Query, new ToolInput(
                new NumberParam("delay", false, 0, PlayTools.MaxCaptureDelay),
                new WholeParam("width", ViewTools.MinSide), new WholeParam("height", ViewTools.MinSide)),
            typeof(PlayCaptureView), PlayTools.Capture,
            tail: limits => TimeSpan.FromSeconds(limits.TailSeconds + PlayTools.MaxCaptureDelay)),
        Edit("cutscene_create", ToolHints.Adding,
            EditTools.Input(false, Text("name", true),
                new TextParam("kind", false, CutsceneEditTools.Kinds, CutsceneEditTools.Kinds[0]),
                new NumberParam("duration", false, double.NegativeInfinity)),
            CutsceneEditTools.Create, ToolGroup.Cutscenes, typeof(CutsceneCreateResult)),
        Edit("cutscene_add_entity", ToolHints.Adding, EditTools.Input(false,
                Text("cutscene", true),
                Text("type", true),
                Text("name", true),
                Text("template"),
                new PlaceParam("position", false),
                new RotationParam("orientation", false),
                new FieldsParam("fields", false)),
            CutsceneEditTools.AddEntity, ToolGroup.Cutscenes),
        Edit("cutscene_add_event", ToolHints.Adding, EditTools.Input(false,
                Text("cutscene", true),
                Text("type", true),
                new NumberParam("time", true, double.NegativeInfinity),
                new TextListParam("targets", true),
                new NumberParam("length", false, double.NegativeInfinity),
                new FieldsParam("fields", false)),
            CutsceneEditTools.AddEvent, ToolGroup.Cutscenes),
        // The plan checks the inputs that the kind and the frame take, and the times, so its refusals name them.
        Edit("cutscene_add_shot", ToolHints.Adding, EditTools.Input(false,
                Text("cutscene", true),
                new TextParam("kind", true, CutsceneEditTools.ShotKinds, null),
                new TextParam(ShotSpec.FrameInput, false, CutsceneEditTools.ShotFrames, null),
                new NumberParam(ShotSpec.StartInput, true, double.NegativeInfinity),
                new NumberParam(ShotSpec.LengthInput, true, double.NegativeInfinity),
                Text(ShotSpec.CameraInput),
                new PlaceParam(ShotSpec.PositionInput, false),
                new PlaceParam(ShotSpec.LookAtInput, false),
                new PointParam(ShotSpec.OffsetInput, false),
                new RowsParam(ShotSpec.PointsInput, false, CutsceneEditTools.ShotKeyRow),
                new FlagParam("extend_duration")),
            CutsceneEditTools.AddShot, ToolGroup.Cutscenes, typeof(CutsceneShotResult)),
        Edit("cutscene_move_events", ToolHints.Changing, EditTools.Input(false,
                new RowsParam("events", true, CutsceneEditTools.EventRow),
                new NumberParam("time_delta", false, double.NegativeInfinity),
                new NumberParam("length_delta", false, double.NegativeInfinity)),
            CutsceneEditTools.MoveEvents, ToolGroup.Cutscenes),
        // The duration and the flags are absolute values, so a second call changes nothing (section 7.0).
        Edit("cutscene_set_duration", ToolHints.ChangingIdempotent,
            EditTools.Input(false, Text("cutscene", true), new NumberParam("seconds", true, double.NegativeInfinity)),
            CutsceneEditTools.SetDuration, ToolGroup.Cutscenes),
        Edit("cutscene_set_flags", ToolHints.ChangingIdempotent,
            EditTools.Input(false, Text("entity", true), new TextListParam("flags", true, minItems: 0)),
            CutsceneEditTools.SetFlags, ToolGroup.Cutscenes),
        Edit("sound_create", ToolHints.Adding, VoiceEditTools.CreateSoundInput, VoiceEditTools.CreateSound,
            ToolGroup.Cutscenes, typeof(VoiceEditResult)),
        SessionTool("save", ToolHints.Changing, ToolInput.None, typeof(SaveView), SaveTools.Save),
        SessionTool("undo", ToolHints.Changing, ToolInput.None, typeof(HistoryStepView), HistoryTools.Undo),
        SessionTool("redo", ToolHints.Changing, ToolInput.None, typeof(HistoryStepView), HistoryTools.Redo),
        // A step can remove data, so the hints of the batch are the hints of its worst step.
        SessionTool("edit_batch", ToolHints.Changing, new ToolInput(Text("label"),
                new StepsParam("steps", () => BatchTool.StepTools), EditTools.Preview, EditTools.WithPatch),
            typeof(BatchResult), BatchTool.Run),
        SessionTool("export_mod", ToolHints.Changing, new ToolInput(
                new ChoicesParam("targets", PublishTools.Targets),
                new ChoicesParam("formats", PublishTools.Formats),
                new FlagParam("replace_version")),
            typeof(ExportView), PublishTools.Export, limits => TimeSpan.FromMinutes(limits.ExportMinutes)),
        SessionTool("publish_checklist", ToolHints.Query, ToolInput.None, typeof(ChecklistView), PublishTools.Checklist),
        PlayTool("play", ToolHints.Changing, new ToolInput(
                new TextParam("start", true, PlayTools.Starts, null),
                Text("system"),
                new PointParam("position", false, BuilderTools.MaxCoordinate),
                new PointParam("orientation", false),
                Text("base")),
            typeof(PlayRequestView), PlayTools.Play),
        // A stop removes no data and starts nothing. Pause does not keep a game of the agent running.
        PlayTool("play_stop", new ToolHints(ReadOnly: false, Destructive: false, Idempotent: false), ToolInput.None,
            typeof(PlayStopView), PlayTools.Stop, runsInPause: true),
        View("open_view", ToolGroup.Studio, ToolHints.View, new ToolInput(Text("system"), Text("mission"), Text("cutscene"),
                Text("item")),
            typeof(OpenedView), ViewTools.OpenView),
        View("select_items", ToolGroup.Studio, ToolHints.View,
            new ToolInput(new TextListParam("refs", true), new FlagParam("frame", true)),
            typeof(SelectionView), ViewTools.SelectItems),
        View("render_scene", ToolGroup.Scene, ToolHints.Query, new ToolInput(
                Text("system"),
                new GroupParam("camera", [
                    new PointParam("position", true, ShotCamera.MaxCoordinate),
                    new PointParam("look_at", true, ShotCamera.MaxCoordinate),
                    new NumberParam("fov", false, ShotCamera.MinFov, ShotCamera.MaxFov),
                ]),
                new TextListParam("frame", false),
                Width, Height,
                new FlagParam("zones", true)),
            typeof(SceneShotView), ViewTools.RenderScene),
        View("render_cutscene", ToolGroup.Cutscenes, ToolHints.Query,
            new ToolInput(Text("cutscene", true), new NumberParam("time", false, 0), Text("camera"),
                new TextParam("context", false, ["auto", "space", "script_only"], "auto"),
                new WholeParam("use", 0, 0), Text("script"), Text("system"), Text("anchor"),
                new PlaceParam("anchor_at", false),
                new FlagParam("script_objects", true), new FlagParam("mission_objects", true),
                Width, Height),
            typeof(CutsceneShotView), ViewTools.RenderCutscene),
        View("capture_panel", ToolGroup.Studio, ToolHints.Query,
            new ToolInput(new TextParam("panel", true, Names<AgentPanel>(), null)),
            typeof(PanelShotView), ViewTools.CapturePanel),
    ];

    /// <summary>The tool with a name, or null.</summary>
    public static StudioTool? Find(string name) => All.FirstOrDefault(t => t.Name == name);

    /// <summary>The tools of a host that only reads: each tool that changes nothing (section 6.2 of the MCP1 design).
    /// An editor tool stays in the list and gives <c>not_available</c> in the host without a window.</summary>
    public static IReadOnlyList<StudioTool> ReadOnly { get; } = All.Where(t => t.Hints.ReadOnly).ToList();

    /// <summary>
    /// Runs the session part of a call on the thread that owns the session: the host and the group checks, the check
    /// of the arguments, and the handler. A refusal is a tool error with its kind and its detail code. A result gives
    /// the revision of the session part (section 8.6, item 3 of the MCP1 design).
    /// </summary>
    /// <remarks>
    /// <para>An exception of a handler or of a tail that is not a refusal is a fault of the server. The call then gives
    /// the error <c>step_failed</c> with the detail <c>ToolFailed</c>, so the agent reads a code and the audit log has
    /// the call. An edit tool runs its commands in a batch, and the batch cancels at the exception. So nothing
    /// changed.</para>
    /// <para>Pause refuses each tool that changes the data, writes files or starts a play (decision D734). The host gets
    /// each refusal of a tool that changes something, except of a preview, for its Console (section 8.5 of the MCP1
    /// design). The error <c>needs_confirmation</c> asks and does not refuse (section 8.1), so the host does not get
    /// it.</para>
    /// </remarks>
    /// <exception cref="ArgumentException">The table has no tool with the name. The SDK binding refuses an unknown
    /// tool before it queues the call.</exception>
    public static ToolStep Run(AgentHost host, string name, JsonObject? arguments)
    {
        var tool = Find(name) ?? throw new ArgumentException($"The tool table has no tool {name}.", nameof(name));
        // The checks before the read of the arguments read the flag preview from the JSON, so a refused preview adds no
        // Console entry either.
        if (Unavailable(host, tool) is { } unavailable)
            return Refuse(host, tool, unavailable, AsksPreview(arguments));
        if (host.Paused && tool.Pausable)
        {
            return Refuse(host, tool, new EditError(EditErrorKind.Paused, "Paused", AgentTexts.Error("paused")),
                AsksPreview(arguments));
        }
        ToolStep step;
        ToolArgs? args = null;
        // The audit line of a call that read files names them, also when the call gives an error.
        List<AuditInput> inputs = [];
        try
        {
            args = tool.Input.Read(name, arguments);
            step = tool.Run(new ToolCall(host, name, args) { Inputs = inputs });
        }
        catch (EditException e)
        {
            // Arguments that do not pass the input check give no args. The flag then comes from the JSON.
            return Refuse(host, tool, e.Error, args?.Flag("preview") ?? AsksPreview(arguments)).WithInputs(inputs);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return Failed(name, e).WithInputs(inputs);
        }
        var revision = host.Session?.Revision;
        if (step.Result is { } result)
            return result.WithRevision(revision).WithInputs(inputs);
        var tail = step.Tail!;
        return ToolStep.Then(async (cancel, progress) =>
        {
            try
            {
                return (await tail(cancel, progress).ConfigureAwait(false)).WithRevision(revision).WithInputs(inputs);
            }
            catch (EditException e)
            {
                return ToolResult.Failure(e.Error).WithInputs(inputs);
            }
            catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
            {
                return Failed(name, e).WithInputs(inputs);
            }
        });
    }

    /// <summary>The error of a tool that the host does not have, or of a tool of a group that the user hides, or
    /// null.</summary>
    internal static EditError? Unavailable(AgentHost host, StudioTool tool)
    {
        var hosts = host.Kind == AgentHostKind.Editor ? ToolHosts.Editor : ToolHosts.Headless;
        if ((tool.Hosts & hosts) == 0)
            return new EditError(EditErrorKind.NotAvailable, "EditorOnly", AgentTexts.Error("editor_only", ("tool", tool.Name)));
        return host.HiddenGroups.Contains(tool.Group) ? GroupHidden(tool.Group) : null;
    }

    /// <summary>True when the arguments of a call ask for a preview: <c>"preview": true</c>.</summary>
    internal static bool AsksPreview(JsonObject? arguments) =>
        arguments?["preview"] is JsonValue value && value.TryGetValue<bool>(out var preview) && preview;

    /// <summary>The tool error of a refusal. The host gets the refusal of a tool that changes data, except of a preview
    /// and of a question (<c>needs_confirmation</c>), for its Console.</summary>
    private static ToolResult Refuse(AgentHost host, StudioTool tool, EditError error, bool preview)
    {
        if (tool.Changes && !preview && error.Kind != EditErrorKind.NeedsConfirmation)
            host.Refused(tool.Name, error);
        return ToolResult.Failure(error);
    }

    /// <summary>The error of a tool of a group that the user hides (decision D725 of the MCP1 design). A view tool and
    /// an edit tool also give it for an item of such a group.</summary>
    internal static EditError GroupHidden(ToolGroup group) => new(EditErrorKind.NotAvailable, "GroupHidden",
        AgentTexts.Error("group_hidden", ("group", Snake(group.ToString()))));

    /// <summary>The error of a call whose handler or tail failed with an exception (see <see cref="Run"/>).</summary>
    internal static ToolResult Failed(string tool, Exception e) => ToolResult.Failure(EditErrorKind.StepFailed, "ToolFailed",
        AgentTexts.Error("tool_failed", ("tool", tool), ("reason", e.Message)));

    /// <summary>The snake case of an enum name, as the JSON of the results writes it, for example
    /// <c>lower_mod</c>.</summary>
    internal static string Snake(string name) => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name);

    /// <summary>The JSON names of the values of an enum, in the order of the enum, for the words of an argument. The
    /// results write the same names.</summary>
    internal static IReadOnlyList<string> Names<T>() where T : struct, Enum =>
        Enum.GetValues<T>().Select(v => Snake(v.ToString())).ToList();

    private static TextParam Text(string name, bool required = false) => new(name, required, null, null);

    /// <param name="runsDuringLoad">True for a tool whose call also runs while the editor loads the game data (see
    /// <see cref="StudioTool.RunsDuringLoad"/>).</param>
    private static StudioTool Query(string name, ToolGroup group, ToolInput input, Type output, Func<ToolCall, ToolStep> run,
        ToolHosts hosts = ToolHosts.Both, bool runsDuringLoad = false) =>
        new(name, ToolKind.Query, group, hosts, ToolHints.Query, input, output, run) { RunsDuringLoad = runsDuringLoad };

    /// <summary>A view tool (section 7.7 of the MCP1 design). Only the editor host has the views.</summary>
    private static StudioTool View(string name, ToolGroup group, ToolHints hints, ToolInput input, Type output,
        Func<ToolCall, ToolStep> run) => new(name, ToolKind.View, group, ToolHosts.Editor, hints, input, output, run);

    /// <summary>A tool of the session as a whole, of the group Studio (section 7.6 of the MCP1 design), for example
    /// <c>undo</c>. It cannot be a step of <c>edit_batch</c>.</summary>
    /// <param name="tail">The time limit of the tail of the tool, or null for the tail limit of the limits.</param>
    private static StudioTool SessionTool(string name, ToolHints hints, ToolInput input, Type output,
        Func<ToolCall, ToolStep> run, Func<AgentLimits, TimeSpan>? tail = null) =>
        new(name, ToolKind.Session, ToolGroup.Studio, ToolHosts.Both, hints, input, output, run)
        {
            TailLimit = tail ?? StudioTool.TailOfLimits,
        };

    /// <summary>A play tool of sections 7.4 and 7.6 of the MCP1 design, in the group Play. Only the editor host can
    /// play (decision D739).</summary>
    /// <param name="runsInPause">True for a tool that Pause does not refuse (see <see cref="StudioTool.RunsInPause"/>).</param>
    /// <param name="tail">The time limit of the tail of the tool, or null for the tail limit of the limits.</param>
    private static StudioTool PlayTool(string name, ToolHints hints, ToolInput input, Type output,
        Func<ToolCall, ToolStep> run, bool runsInPause = false, Func<AgentLimits, TimeSpan>? tail = null) =>
        new(name, ToolKind.Play, ToolGroup.Play, ToolHosts.Editor, hints, input, output, run)
        {
            RunsInPause = runsInPause,
            TailLimit = tail ?? StudioTool.TailOfLimits,
        };

    /// <summary>An edit tool (section 7.3 of the MCP1 design). Its result is the result of the command layer, and it
    /// can be a step of <c>edit_batch</c>. A data tool is in the group Studio.</summary>
    /// <param name="output">The type of a result that adds parts to the result of the command layer, or null.</param>
    private static StudioTool Edit(string name, ToolHints hints, ToolInput input, Func<ToolCall, ToolStep> run,
        ToolGroup group = ToolGroup.Studio, Type? output = null) =>
        new(name, ToolKind.Edit, group, ToolHosts.Both, hints, input, output ?? typeof(EditResult), run);

    /// <summary>A generic edit tool (section 7.2 of the MCP1 design), in the group Studio. It takes items of each kind,
    /// also mission items. So its result also gives the inverse and the row moves of the mission commands that it ran
    /// (<see cref="EditToolResult"/>).</summary>
    private static StudioTool Item(string name, ToolHints hints, ToolInput input, Func<ToolCall, ToolStep> run) =>
        new(name, ToolKind.Edit, ToolGroup.Studio, ToolHosts.Both, hints, input, typeof(EditToolResult), run);

    /// <summary>A mission edit tool (section 7.4 of the MCP1 design), in the group Missions. It is an edit tool, and
    /// its result also gives the inverse and the row moves of its mission commands (<see cref="EditToolResult"/>).</summary>
    private static StudioTool Mission(string name, ToolHints hints, ToolInput input, Func<ToolCall, ToolStep> run) =>
        new(name, ToolKind.Edit, ToolGroup.Missions, ToolHosts.Both, hints, input, typeof(EditToolResult), run);

    /// <summary>An asset write of a prop group (section 7.3 of the MCP1 design), in the group Scene. It writes files at
    /// once, outside the edit history, so it cannot be a step of <c>edit_batch</c>. Its result has the form of the
    /// result of an edit.</summary>
    private static StudioTool AssetWrite(string name, ToolHints hints, ToolInput input, Func<ToolCall, ToolStep> run) =>
        new(name, ToolKind.AssetWrite, ToolGroup.Scene, ToolHosts.Both, hints, input, typeof(EditResult), run);
}
