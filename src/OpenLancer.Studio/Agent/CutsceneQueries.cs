using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Thn;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Studio.Agent;

/// <summary>The layer that gives a cutscene script (tool <c>list_cutscenes</c>).</summary>
internal enum CutsceneLayer
{
    /// <summary>The base data gives the script, and no mod changes it.</summary>
    Base,

    /// <summary>A lower mod changes the script.</summary>
    LowerMod,

    /// <summary>The active mod changes the script.</summary>
    ActiveMod,

    /// <summary>The active mod adds the script.</summary>
    New,
}

/// <summary>A cutscene script of the edit view (tool <c>list_cutscenes</c>).</summary>
/// <param name="Ref">The <c>thn:</c> reference.</param>
/// <param name="Category">The folder group of the Cutscenes tab, for example <c>bases</c> or <c>mods</c>.</param>
/// <param name="Duration">The duration in seconds, or null when the editor cannot read the script.</param>
/// <param name="Unsaved">True when the session has an edit of the script that it did not save.</param>
/// <param name="Space">True for a script of the kind space (see <see cref="EditSession.CutsceneScriptKind"/>).</param>
internal sealed record CutsceneRow(string Ref, string Path, CutsceneFolder Category, CutsceneLayer Kind, float? Duration,
    bool Unsaved, bool Space);

/// <summary>How the game plays a cutscene script in a context of <see cref="PlayContextView"/>.</summary>
internal enum PlayContextKind
{
    /// <summary>A room plays the script, for example as its start script or as a story cutscene.</summary>
    Room,

    /// <summary>The game plays the START_MOTION events of the script on a room NPC.</summary>
    Fidget,

    /// <summary>A mission line (<c>Act_CallThorn</c>) plays the script in space.</summary>
    Space,
}

/// <summary>
/// A context in which the game plays a cutscene script, from the INI lines of W (tool <c>get_cutscene</c>). The Cutscene
/// tab of the editor makes its context choices from the same lines.
/// </summary>
internal sealed record PlayContextView(PlayContextKind Kind)
{
    /// <summary>The nickname of the base of a room, or null.</summary>
    public string? Base { get; init; }

    /// <summary>The nickname of the room, or null.</summary>
    public string? Room { get; init; }

    /// <summary>How a room plays the script, or null for a fidget and for space.</summary>
    public ThnRoomRole? Role { get; init; }

    /// <summary>The stand marker of the room NPC of a fidget, or null.</summary>
    public string? Spot { get; init; }

    /// <summary>The system of a space context, or null when no rule finds the system of the mission line.</summary>
    public string? System { get; init; }

    /// <summary>The reference of the trigger of the mission line of a space context, else null.</summary>
    public string? Trigger { get; init; }

    /// <summary>The anchor of the mission line of a space context, else null.</summary>
    public string? MainObject { get; init; }
}

/// <summary>An entity or an event of a cutscene.</summary>
/// <param name="Ref">The <c>thn:</c> reference: <c>#entity/&lt;name&gt;</c>, or <c>#event/&lt;index&gt;</c>.</param>
/// <param name="Type">The THN name of the type, for example <c>CAMERA</c> or <c>START_SOUND</c>, or null.</param>
internal sealed record CutsceneElementView(string Ref, ThnElementKind Element, string? Type)
{
    /// <summary>The name of an entity, else null.</summary>
    public string? Name { get; init; }

    /// <summary>The template of an entity, else null.</summary>
    public string? Template { get; init; }

    /// <summary>The flags of an entity that are on, as <c>cutscene_set_flags</c> takes them. Null for an event, and for
    /// a flags value that the engine cannot read.</summary>
    public IReadOnlyList<string>? Flags { get; init; }

    /// <summary>The time of an event in seconds, else null.</summary>
    public float? Time { get; init; }

    /// <summary>The length of an event in seconds, or null when it has none.</summary>
    public float? Length { get; init; }

    /// <summary>The entity names that an event targets.</summary>
    public IReadOnlyList<string> Targets { get; init; } = [];

    /// <summary>The value of each key of the element that <c>set_fields</c> sets, by its THN path, in the JSON form of
    /// <see cref="ThnJson"/> (see <see cref="CutsceneQueries.Fields"/>).</summary>
    public IReadOnlyDictionary<string, JsonNode> Fields { get; init; } = new Dictionary<string, JsonNode>();

    /// <summary>Why the edit tools do not change this entity, or null. A later entity with the same name hides it, so
    /// its reference names the later entity, and its fields are empty.</summary>
    public string? ReadOnlyReason { get; init; }

    /// <summary>The notes of an element of a space script, as the Inspector shows them (see
    /// <see cref="SpaceCutsceneChecks.NotesOf"/>). They are info, not problems. Empty for an element of a room
    /// script.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>A cutscene with its problems and one page of its entities and events (tool <c>get_cutscene</c>).</summary>
/// <param name="ReadOnlyReason">Why the editor cannot change the cutscene, or null.</param>
/// <param name="Entities">The entities of the page.</param>
/// <param name="Events">The events of the page.</param>
/// <param name="EntityCount">The number of entities of the script.</param>
/// <param name="EventCount">The number of events of the script.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last page.</param>
internal sealed record CutsceneView(string Ref, float Duration, string? ReadOnlyReason,
    IReadOnlyList<CutsceneElementView> Entities, IReadOnlyList<CutsceneElementView> Events, IReadOnlyList<Problem> Problems,
    int EntityCount, int EventCount, string? NextCursor)
{
    /// <summary>The contexts in which the game plays the script (see <see cref="CutsceneQueries.PlaysIn"/>).</summary>
    public IReadOnlyList<PlayContextView> PlaysIn { get; init; } = [];

    /// <summary>The problems of the space checks of a space script (see
    /// <see cref="EditSession.SpaceScriptProblems"/>).</summary>
    public IReadOnlyList<Problem> SpaceProblems { get; init; } = [];

    /// <summary>The first INI lines of W that name the script (see <see cref="EditSession.CutsceneUsedBy"/>). A retail
    /// fidget has more than a hundred lines, and each page gives them. So the view gives the first rows only, and
    /// <c>find_references</c> pages them all.</summary>
    public IReadOnlyList<CutsceneUseRow> UsedBy { get; init; } = [];

    /// <summary>The number of INI lines of W that name the script.</summary>
    public int UsedByTotal { get; init; }

    /// <summary>The completeness of a space script, or null for a room script (see
    /// <see cref="CutsceneCompleteness"/>).</summary>
    public CompletenessStepsView? Steps { get; init; }
}

/// <summary>An INI line of W that names a cutscene script (see <see cref="EditSession.CutsceneUsedBy"/>).</summary>
/// <param name="File">The install path of the INI file.</param>
/// <param name="Section">The name of the section, as the file has it.</param>
/// <param name="Key">The key of the line, as the file has it.</param>
/// <param name="Ref">The canonical reference of the section. A mission line gives the <c>trg:</c> reference of its
/// trigger.</param>
internal sealed record CutsceneUseRow(string File, string Section, string Key, string Ref);

/// <summary>The cutscene query tools of section 7.1 of the MCP1 design.</summary>
internal static class CutsceneQueries
{
    /// <summary>The install paths of the cutscene scripts of each edit view. The edit view changes only with a save, so
    /// the scan of the files runs once for each one.</summary>
    private static readonly ConditionalWeakTable<ModOverlay, IReadOnlyList<string>> Paths = new();

    /// <summary>
    /// Lists the cutscene scripts of the edit view and the new scripts of the session, without the saved new scripts that
    /// W deleted or moved (see <see cref="EditSession.GoneCutscenes"/>). The input <c>system</c> keeps
    /// only the scripts that a mission line of W plays in that system (see <see cref="EditSession.SpaceScenes"/>). The
    /// kind of each script comes only for the rows of the page.
    /// </summary>
    public static ToolStep ListCutscenes(ToolCall call)
    {
        var session = call.Session;
        var category = call.Args.Text("category");
        var text = call.Args.Text("text");
        var system = call.Args.Text("system") is { } given ? SceneQueries.System(session, given).Nickname : null;
        var files = Paths.GetValue(session.EditView,
            view => VfsFiles.Find(view.CreateFileSystem(), ".thn").Select(p => VfsPath.Normalize(p) ?? p).ToList());
        // A saved new cutscene that W deleted or moved is still a file of the edit view until the save.
        var rows = files.Except(session.GoneCutscenes, VfsPath.Comparer).Concat(session.NewCutscenes)
            .Distinct(VfsPath.Comparer)
            .Where(p => category == null || AgentTools.Snake(CutsceneCatalog.FolderOf(p).ToString()) == category)
            .Where(p => ToolCall.Matches(text, p))
            .Where(p => system == null || PlaysInSystem(session, p, system))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return ToolResult.Of(call.Paged(rows, path => new CutsceneRow(Ref(path), path, CutsceneCatalog.FolderOf(path),
            Kind(session.CutsceneSource(path)), session.Cutscene(path)?.Duration, session.HasUnsavedCutsceneEdits(path),
            session.CutsceneScriptKind(path) == ThnScriptKind.Space)));
    }

    /// <summary>True when a mission line of W plays a script in a system.</summary>
    private static bool PlaysInSystem(EditSession session, string path, string system) =>
        session.PlaysInSpace(path) &&
        session.SpaceScenes.Of(path).Any(u => string.Equals(u.System, system, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gives a cutscene with its problems and one page of its elements: the entities first, then the events, in the
    /// order of the script. A large retail script has more than a thousand elements, and their fields are larger than
    /// the size limit of a result (section 8.4 of the MCP1 design). So the elements come in pages, as the rows of a list
    /// tool do, and the views are made only for the page.
    /// </summary>
    public static ToolStep GetCutscene(ToolCall call)
    {
        var session = call.Session;
        var reference = ItemRefs.Parse(call.Args.Text("ref")!);
        var path = ItemRefs.ResolveCutscene(session, reference);
        var model = session.Cutscene(path)!;
        var elements = model.Entities.Select(e => new ThnRef(path, ThnElementKind.Entity, e.Id))
            .Concat(model.Events.Select(e => new ThnRef(path, ThnElementKind.Event, e.Id))).ToList();
        var page = call.Paged(elements, e => Element(session, e));
        return ToolResult.Of(new CutsceneView(Ref(path), model.Duration, session.CutsceneReadOnlyReason(path),
            page.Rows.Where(e => e.Element == ThnElementKind.Entity).ToList(),
            page.Rows.Where(e => e.Element == ThnElementKind.Event).ToList(),
            session.CutsceneErrors(path).Select(d => AgentRows.ProblemOf(session, d)).ToList(),
            model.Entities.Count, model.Events.Count, page.NextCursor)
        {
            PlaysIn = PlaysIn(session, path),
            // A space problem is about the script itself, not about a change of the active mod in the game data. So it
            // has no note of the Problems section.
            SpaceProblems = session.SpaceScriptProblems(path).Select(d => Problem.From(d, Ref(path))).ToList(),
            UsedBy = UsedBy(session, path, call.Limits.ListRows),
            UsedByTotal = session.CutsceneUsedBy(path).Count,
            Steps = CutsceneCompleteness.Of(session, path) is { } report ? AgentRows.StepsOf(session, report) : null,
        });
    }

    /// <summary>The first INI lines of W that name a script (see <see cref="EditSession.CutsceneUsedBy"/>), each with
    /// the reference of its section. An unsaved line counts at once.</summary>
    /// <param name="rows">The most lines of the result.</param>
    private static IReadOnlyList<CutsceneUseRow> UsedBy(EditSession session, string path, int rows) =>
    [
        .. session.CutsceneUsedBy(path).Take(rows).Select(r => SectionOf(session, r) is { } section
                ? new CutsceneUseRow(r.File, r.Section, r.Key, section)
                : null)
            .OfType<CutsceneUseRow>(),
    ];

    /// <summary>
    /// The contexts in which the game plays a script, from the INI lines of W (see
    /// <see cref="EditSession.CutsceneReferences"/>): each room that plays it, each room NPC whose fidget it is, and
    /// each mission line that plays it in space, one context for each system of the line (see
    /// <see cref="EditSession.SpaceScenes"/>). A fidget without a room comes only when no <c>[MRoom] fixture</c> names
    /// the script. An unsaved line counts at once. The contexts need no loaded game data, so both hosts give them.
    /// </summary>
    internal static IReadOnlyList<PlayContextView> PlaysIn(EditSession session, string path)
    {
        var references = session.CutsceneReferences;
        var contexts = references.Rooms(path).Select(use => use.Role == ThnRoomRole.Fixture
            ? new PlayContextView(PlayContextKind.Fidget) { Base = use.Base, Room = use.Room, Spot = use.Spot }
            : new PlayContextView(PlayContextKind.Room) { Base = use.Base, Room = use.Room, Role = use.Role }).ToList();
        if (references.IsFidget(path) && contexts.All(c => c.Kind != PlayContextKind.Fidget))
            contexts.Add(new PlayContextView(PlayContextKind.Fidget));
        if (references.PlaysInSpace(path))
        {
            contexts.AddRange(session.SpaceScenes.Of(path).Select(use => new PlayContextView(PlayContextKind.Space)
            {
                System = use.System, Trigger = SectionOf(session, use.Line), MainObject = use.MainObject,
            }));
        }
        return contexts.Distinct().ToList();
    }

    /// <summary>The canonical reference of the section of an INI line of W that names a cutscene, or null when W does
    /// not have it. The section of a mission line is its trigger, so it gives the <c>trg:</c> reference.</summary>
    internal static string? SectionOf(EditSession session, ThnReference line) =>
        session.WorkingSections(line.File) is { } sections && line.SectionIndex < sections.Count
            ? ItemRefs.Canonical(session, new SectionRef(line.File, SectionIdentity.Of(sections, line.SectionIndex)))
            : null;

    /// <summary>The view of an entity or an event of W of a cutscene.</summary>
    internal static CutsceneElementView Element(EditSession session, ThnRef element)
    {
        var model = session.Cutscene(element.Path)!;
        var table = model.Element(element.Kind, element.Id)!.Table;
        var type = ThnSchema.TypeOf(element.Kind, table, session.ThnSymbols);
        var reference = ItemRefs.Of(session, element);
        var symbols = session.ThnSymbols;
        IReadOnlyList<string> notes = session.CutsceneScriptKind(element.Path) == ThnScriptKind.Space
            ? SpaceCutsceneChecks.NotesOf(element.Kind, type)
            : [];
        if (element.Kind == ThnElementKind.Entity)
        {
            var name = ThnScriptModel.NameOf(table);
            // The reference of an entity names the entity that the engine uses for the name. When a later entity has
            // the same name, set_fields with the fields of this entity would change the later entity. So the view
            // gives no fields for it, and tells why.
            var hidden = name != null && model.EntityNamed(name)?.Id != element.Id;
            return new CutsceneElementView(reference, ThnElementKind.Entity, type)
            {
                Name = name,
                Template = (table[TemplateKey] as ThnText)?.Value,
                Flags = FlagsOf(table, symbols),
                Fields = hidden ? new Dictionary<string, JsonNode>() : Fields(session, ThnElementKind.Entity, type, table),
                ReadOnlyReason = hidden ? AgentTexts.Error("cutscene_entity_hidden") : null,
                Notes = notes,
            };
        }
        var props = table.List.Length > 3 ? table.List[3] as ThnTable : null;
        return new CutsceneElementView(reference, ThnElementKind.Event, type)
        {
            Time = table.List.Length > 0 && table.List[0] is ThnNumber time ? time.Value : null,
            Length = props?["duration"] is ThnNumber length ? length.Value : null,
            Targets = table.List.Length > 2 ? Targets(table.List[2]) : [],
            Fields = Fields(session, ThnElementKind.Event, type, table),
            Notes = notes,
        };
    }

    /// <summary>The key of the template of an entity.</summary>
    private const string TemplateKey = "template_name";

    /// <summary>The keys of an entity that the view gives as own properties, not in its fields.</summary>
    private static readonly string[] OwnKeys = [ThnScriptModel.EntityNameKey, "type", TemplateKey, ThnFlags.Key];

    /// <summary>
    /// The value of each key of an element that <c>set_fields</c> sets, by its THN path, in the JSON form of
    /// <see cref="ThnJson"/>. Each value goes back into <c>set_fields</c> without a change. A record gives the keys in
    /// it, at each depth, but a curve stays one value. An entity leaves out its name, its type, its template and its
    /// flags, which the view gives as own properties. An event gives the keys of its props. Its time, type and targets
    /// are own properties.
    /// </summary>
    /// <remarks>A key that a path cannot name, for example a key with a '.', is not in the fields. No retail key has
    /// one.</remarks>
    internal static IReadOnlyDictionary<string, JsonNode> Fields(EditSession session, ThnElementKind kind, string? type,
        ThnTable element)
    {
        var fields = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        void Add(string prefix, ThnTable record)
        {
            foreach (var (key, value) in record.Record)
            {
                var text = prefix.Length == 0 ? key : prefix + ThnPath.Separator + key;
                if (ThnPath.Problem(text) != null || key.Contains(ThnPath.Separator) || prefix.Length == 0 &&
                    kind == ThnElementKind.Entity && OwnKeys.Contains(key, StringComparer.Ordinal))
                    continue;
                var row = ThnSchema.Find(kind, type, new ThnPath(text));
                if (value is ThnTable { IsRecord: true } inner && row?.Kind != ThnKeyKind.Curve)
                    Add(text, inner);
                else
                    fields[text] = ThnJson.Write(row, value, session.ThnSymbols, session.ThnEvaluator);
            }
        }

        if (kind == ThnElementKind.Entity)
            Add("", element);
        else if (element.List.Length > 3 && element.List[3] is ThnTable { IsRecord: true } props)
            Add("props", props);
        return fields;
    }

    /// <summary>The flags of an entity that are on, in the order of the Inspector, or null when the engine cannot read
    /// the value.</summary>
    private static IReadOnlyList<string>? FlagsOf(ThnTable entity, IReadOnlyDictionary<string, ThnSymbolInfo> symbols)
    {
        var sound = ThnFlags.IsSound(entity, symbols);
        try
        {
            var on = ThnFlags.On(entity[ThnFlags.Key], sound, symbols);
            return ThnFlags.Shown(sound).Where(on.Contains).ToList();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The <c>thn:</c> reference of a cutscene script.</summary>
    internal static string Ref(string path) => ItemRefs.Format(new ItemReference(ItemRefKind.Cutscene, "") { Path = path });

    /// <summary>
    /// The item reference of a place in a cutscene, for example the place of a problem of the cutscene checks or of a
    /// Console entry: the element that the place names in W now (see <see cref="ThnLocation.ElementIn"/>), or else the
    /// script. An element with a twin gives the script too, because the reference of an entity names the last entity
    /// with its name, and the place could name the twin (see <see cref="ThnLocation.Of"/>).
    /// </summary>
    internal static string RefOf(EditSession session, ThnLocation place)
    {
        var path = session.CutsceneDocument(place.Path)?.Path ?? VfsPath.Normalize(place.Path) ?? place.Path;
        var script = session.Cutscene(path);
        if (script == null || place.Kind is not { } kind || place.ElementIn(script) is not { } element)
            return Ref(path);
        var located = new ThnRef(path, kind, element.Id);
        return ThnLocation.Of(script, located).Kind == null ? Ref(path) : ItemRefs.Of(script, located);
    }

    private static IReadOnlyList<string> Targets(ThnValue value) => value switch
    {
        ThnText text => [text.Value],
        ThnTable table => table.List.OfType<ThnText>().Select(t => t.Value).ToList(),
        _ => [],
    };

    private static CutsceneLayer Kind(ThnFileSource source) => source.Kind switch
    {
        ThnFileKind.NewHere => CutsceneLayer.New,
        ThnFileKind.PatchedHere or ThnFileKind.WholeFileHere => CutsceneLayer.ActiveMod,
        _ => source.ChangedByLowerMod ? CutsceneLayer.LowerMod : CutsceneLayer.Base,
    };
}
