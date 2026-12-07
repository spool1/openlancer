using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    private readonly Dictionary<string, ThnDocument> cutscenes = new(VfsPath.Comparer);

    /// <summary>Why a cutscene path that the session tried to open has no document.</summary>
    private readonly Dictionary<string, string> cutsceneProblems = new(VfsPath.Comparer);

    /// <summary>The errors of <see cref="CutsceneErrors"/> of each cutscene, with what gave them.</summary>
    private readonly Dictionary<string, CutsceneCheckState> cutsceneErrors = new(VfsPath.Comparer);

    /// <summary>The files of the lower layer, made at the first use.</summary>
    private FileSystem? lowerFiles;

    /// <summary>The scan of the INI lines of the edit view that name cutscenes, for the edit view of the scan.</summary>
    private (ModOverlay View, Task<ThnReferences> Scan)? editViewReferences;

    /// <summary>The items of <see cref="BrokenCutsceneItems"/>, for the <see cref="CacheRevision"/> that gave
    /// them.</summary>
    private (int Revision, IReadOnlyList<(ThnItemKind Kind, string Name)> Items)? brokenCutsceneItems;

    /// <summary>The cutscenes of <see cref="ReferrerCutscenes"/>, for the <see cref="CacheRevision"/> that gave
    /// them.</summary>
    private (int Revision, IReadOnlyList<string> Paths)? referrerCutscenes;

    /// <summary>The index of the items that the cutscenes of the edit view use, made at the first use.</summary>
    private CutsceneUses? cutsceneUses;

    /// <summary>The install paths of the cutscene scripts that the session opened, in normal form. A new cutscene that
    /// does not exist now, before New cutscene or after an undo of it, is not in the list.</summary>
    public IReadOnlyCollection<string> OpenCutscenes =>
        cutscenes.Where(c => c.Value.State.Exists).Select(c => c.Key).ToList();

    /// <summary>
    /// The install paths of the cutscenes of W that the active mod adds and that the lower layer does not have: the new
    /// cutscenes of New cutscene, before and after their save, and the whole files of the active mod that the session
    /// opened. The Cutscenes tab and the list of the cutscenes show the new cutscenes before their save.
    /// </summary>
    public IReadOnlyList<string> NewCutscenes =>
        cutscenes.Values.Where(d => d is { Kind: ThnFileKind.NewHere, State.Exists: true }).Select(d => d.Path).ToList();

    /// <summary>
    /// The install paths of the new cutscenes of the active mod that have a saved file and that W deleted or moved (see
    /// <see cref="ThnEdits.DeleteCutscene"/> and <see cref="ThnEdits.MoveCutscene"/>). The game data still has their
    /// files until the next save deletes them. So a list of the cutscenes of the game data leaves them out, as Unity
    /// removes a deleted asset from its list at once.
    /// </summary>
    public IReadOnlyList<string> GoneCutscenes =>
        ActiveMod is not { } mod
            ? []
            : cutscenes.Values.Where(d => d is { Kind: ThnFileKind.NewHere, State.Exists: false } &&
                                          mod.Files.ContainsKey(d.Path)).Select(d => d.Path).ToList();

    /// <summary>
    /// W of a cutscene script (<c>.thn</c>): the cutscene of the lower layer with the patch of the active mod and the
    /// edits, or the whole file of the active mod with the edits. The session opens the cutscene at the first use. The
    /// edit view stays as the files on disk give it.
    /// </summary>
    /// <returns>W, or null when the edit view has no such cutscene or the editor cannot read it.
    /// <see cref="CutsceneReadOnlyReason(string)"/> then tells why.</returns>
    public ThnScriptModel? Cutscene(string path) => CutsceneDocument(path)?.Working;

    /// <summary>B: the cutscene as the lower layer gives it, or null when the lower layer does not have it or the
    /// session cannot open the cutscene.</summary>
    public ThnScriptModel? LowerCutscene(string path) => CutsceneDocument(path)?.Base;

    /// <summary>Where W of a cutscene comes from, or null when the session cannot open the cutscene.</summary>
    public ThnFileKind? CutsceneKind(string path) => CutsceneDocument(path)?.Kind;

    /// <summary>
    /// Why the editor cannot change a cutscene, or null: the session is read-only, the edit view has no such cutscene,
    /// the editor cannot read it, or the file of the active mod for it has an error.
    /// </summary>
    public string? CutsceneReadOnlyReason(string path) =>
        ReadOnlyReason ?? (TryCutscene(path, out var document)
            ? document.State.Exists ? document.ReadOnlyReason : NoCutscene(path)
            : CutsceneProblem(path));

    /// <summary>Why the editor cannot change an element of a cutscene with an edit other than a delete, or null. A
    /// later entity with the same name makes an entity read-only, because the engine does not use it.</summary>
    public string? CutsceneReadOnlyReason(ThnRef element) =>
        CutsceneReadOnlyReason(element.Path) ?? CutsceneDocument(element.Path)!.ReadOnlyReasonOf(element.Kind, element.Id);

    /// <summary>
    /// Where the edit view gets a cutscene from, without opening it: the kind of the file of the active mod, as
    /// <see cref="CutsceneKind"/> gives it after an open, and true when a lower mod adds or changes the cutscene.
    /// </summary>
    /// <exception cref="ArgumentException">The path is not an install path.</exception>
    public ThnFileSource CutsceneSource(string path)
    {
        var normal = InstallPaths.TryParse(path) ?? throw new ArgumentException($"{path} is not an install path.", nameof(path));
        var lowerMods = lower.Any(m => m.Files.ContainsKey(normal) || m.Patches.ContainsKey(normal));
        ThnFileKind kind;
        // A new cutscene that is not saved yet is new here too.
        if (ActiveMod != null && (ActiveMod.Files.ContainsKey(normal) ||
                                  cutscenes.GetValueOrDefault(normal) is { Kind: ThnFileKind.NewHere, State.Exists: true }))
            kind = LowerFiles.FileExists(normal) ? ThnFileKind.WholeFileHere : ThnFileKind.NewHere;
        else
            kind = ActiveMod != null && ActiveMod.Patches.ContainsKey(normal) ? ThnFileKind.PatchedHere : ThnFileKind.Lower;
        return new ThnFileSource(kind, lowerMods);
    }

    /// <summary>True when the session opened a cutscene and its W differs from the state of the open or of the last
    /// save, so a save would write it.</summary>
    public bool HasUnsavedCutsceneEdits(string path) =>
        VfsPath.Normalize(path) is { } normal && cutscenes.TryGetValue(normal, out var document) &&
        document.State != document.Initial;

    /// <summary>The document of a cutscene, or null when the session cannot open it or the cutscene is a new cutscene
    /// that does not exist now.</summary>
    internal ThnDocument? CutsceneDocument(string path) =>
        TryCutscene(path, out var document) && document.State.Exists ? document : null;

    /// <summary>
    /// The install path of a cutscene in the form that the session stores: the letter case of its file, with <c>\</c>
    /// between the parts. A <see cref="ThnRef"/> compares its path with letter case, so a view that names the elements
    /// of a script uses this form, as the results of the commands do. Null when the session cannot open the cutscene.
    /// </summary>
    public string? CutscenePath(string path) => CutsceneDocument(path)?.Path;

    /// <summary>
    /// The install path of a new cutscene of the active mod: <c>DATA\MODS\&lt;mod id&gt;\CUTSCENES\&lt;name&gt;.thn</c>
    /// (decision D67). Null without an active mod. <see cref="ThnEdits.NewCutsceneRefusal"/> checks the name.
    /// </summary>
    public string? NewCutscenePath(string name) =>
        ActiveMod is { } mod ? $@"{ContentPaths.NewCutsceneFolder(mod.Id)}\{name}.thn" : null;

    /// <summary>True when the edit view or W has a file at an install path, in any letter case.</summary>
    internal bool HasCutsceneFile(string normal) =>
        cutscenes.GetValueOrDefault(normal) is { } document
            ? document.State.Exists || ActiveMod?.Files.ContainsKey(normal) == true
            : LowerFiles.FileExists(normal) || ActiveMod != null &&
              (ActiveMod.Files.ContainsKey(normal) || ActiveMod.Patches.ContainsKey(normal));

    /// <summary>The start of the message of an error of a cutscene in the save gate (decision D137 of the M8b
    /// design). A name problem does not crash the game, so its message does not start with it.</summary>
    public const string CutsceneCrash = "The game crashes when it plays this cutscene.";

    /// <summary>The note of the problems of a cutscene that the active mod does not change (see
    /// <see cref="CutsceneProblemsNote"/>).</summary>
    public const string UnchangedCutsceneNote =
        "The active mod does not change this cutscene. A change of the active mod in the game data, for example an " +
        "INI edit, deletes, renames or breaks an item of the cutscene. An animation file of the active mod can also " +
        "remove a clip. Undo that change, or pick another item or clip.";

    /// <summary>
    /// The note of the problems of a cutscene, or null. A cutscene that the active mod does not change has the script of
    /// the lower layer. So only a change of the active mod in the game data gives it a problem (see
    /// <see cref="CutsceneErrors"/>). The note tells that cause and the fix. The Problems section of the Cutscene page
    /// and the problems of the agent results show it, so both give one text.
    /// </summary>
    /// <param name="path">The install path of the cutscene. Another path gives null.</param>
    public string? CutsceneProblemsNote(string path) =>
        InstallPaths.TryParse(path) is { } normal && normal.EndsWith(".thn", StringComparison.OrdinalIgnoreCase)
            ? UnchangedNote(CutsceneSource(normal), HasUnsavedCutsceneEdits(normal))
            : null;

    /// <summary>The rule of <see cref="CutsceneProblemsNote"/>: the note for a cutscene that the edit view gets from the
    /// lower layer, without unsaved edits. A lower cutscene with unsaved edits has the kind
    /// <see cref="ThnFileKind.Lower"/> until the save writes its patch, so it gets no note.</summary>
    internal static string? UnchangedNote(ThnFileSource source, bool unsavedEdits) =>
        source.Kind == ThnFileKind.Lower && !unsavedEdits ? UnchangedCutsceneNote : null;

    /// <summary>
    /// The problems of the checks of a cutscene (<see cref="ThnChecks.Check"/>) that W has and B does not have, with
    /// the game data of W (decision D137 and section 12.1 of the M8b design, decisions D96 and D120 of the M21 design).
    /// The save gate and Play refuse them.
    /// </summary>
    /// <remarks>
    /// <para>An error makes the engine throw when it reads the script or builds the scene, and no code of the game
    /// catches it, so the game crashes. Its message starts with <see cref="CutsceneCrash"/>. A name problem is a template
    /// that names no item, where the scene shows less, for example an entity without a model. Its message tells what the
    /// scene does. Both kinds block the save, because a value of the active mod outside a closed list is an error.</para>
    /// <para>The game data comes from the data lists of W (see <see cref="SessionThnData"/>), so an unsaved INI edit
    /// counts, for example a new costume. B gets the same game data without the answers that the active mod causes
    /// (<see cref="SessionThnData.Lower"/>). So a retail value that is not in the lists gives the same problem in B, and
    /// stays out of the result. A costume that the active mod deletes or renames gives no problem in B, so its problem
    /// in W stays in the result. Each problem keeps the place of the check. B does not give the problems, so each
    /// problem has the origin of the active mod.</para>
    /// <para>The errors of W and B compare by their messages (<see cref="Diagnostic.NewIn"/>). The retail data has a
    /// name problem, so the name problems compare by their elements (see <see cref="NewNameProblems"/>).</para>
    /// <para>A cutscene that the active mod does not change has the same script in W and in B. So it has errors only
    /// when a change of the active mod in the game data removes or breaks an item that it names. The save gate also
    /// checks such a cutscene (see <see cref="CutsceneGateErrors"/>).</para>
    /// <para>The result is cached. The cache checks W or B again when it changes, and both when the game data gives
    /// another answer. The Problems section of the Cutscene page reads the result in each frame.</para>
    /// <para>Empty when the session has no W of the cutscene.</para>
    /// </remarks>
    public IReadOnlyList<Diagnostic> CutsceneErrors(string path)
    {
        if (CutsceneDocument(path) is not { } document)
            return [];
        var known = cutsceneErrors.GetValueOrDefault(document.Path);
        // The game data is the same when nothing changed since the last call, or when the lists still give each answer
        // that the checks read.
        var data = known != null && (known.Revision == CacheRevision || known.Data.Unchanged()) ? known.Data : null;
        if (data != null)
        {
            known!.Revision = CacheRevision;
            if (ReferenceEquals(known.Working, document.Working) && ReferenceEquals(known.Base, document.Base))
                return known.Errors;
        }
        var lower = data != null && ReferenceEquals(known!.Base, document.Base) ? known.Lower : null;
        data ??= new SessionThnData(this, document.Path);
        lower ??= document.Base == null
            ? new ThnCheckResult([], [])
            : ThnChecks.Check(document.Path, document.Base.ToGlobals(), thn, data.Lower);
        var working = ThnChecks.Check(document.Path, document.Working.ToGlobals(), thn, data);
        // The lower layer does not give these problems, so the active mod causes them: its patch, its whole file or its
        // edits.
        var origin = ActiveMod is { } active ? MessageOrigin.Mod(active.Id, ModEvidence.ActiveMod) : null;
        var crashes = Diagnostic.NewIn(lower.Errors, working.Errors)
            .Select(e => e with { Message = $"{CutsceneCrash} {e.Message}" });
        var errors = crashes.Concat(NewNameProblems(document.Working, lower.NameProblems, working.NameProblems))
            .Select(e => e with { Severity = DiagnosticSeverity.Error, Origin = e.Origin ?? origin })
            .ToList();
        var checks = working.Errors.Select(e => e with { Message = $"{CutsceneCrash} {e.Message}" })
            .Concat(working.NameProblems).ToList();
        cutsceneErrors[document.Path] = new CutsceneCheckState(document.Working, document.Base, data, lower, errors, checks)
        {
            Revision = CacheRevision,
        };
        return errors;
    }

    /// <summary>
    /// All problems of the checks of W of a cutscene with the game data of W, before the compare with B (see
    /// <see cref="CutsceneErrors"/>). So the result also has the problems that B has, for example a retail template that
    /// the lists do not have. An error starts with <see cref="CutsceneCrash"/>, as in <see cref="CutsceneErrors"/>. The
    /// Inspector shows these problems at their fields, and the color of a field tells if the save gate refuses the
    /// problem. The result shares the cache of <see cref="CutsceneErrors"/>. Empty when the session has no W of the
    /// cutscene.
    /// </summary>
    public IReadOnlyList<Diagnostic> CutsceneChecks(string path)
    {
        CutsceneErrors(path);
        return CutsceneDocument(path) is { } document && cutsceneErrors.GetValueOrDefault(document.Path) is { } known
            ? known.Checks
            : [];
    }

    /// <summary>
    /// The name problems of W that B does not have. A message names its entity, and the retail data has a name problem:
    /// the PSYS "ring_2" of <c>Intro_waterplanet.thn</c> names the effect "ring", which no effect file has. A compare of
    /// the messages would make such a problem new after a rename of its entity. So a problem of an element of W that
    /// comes from B is new only when its element in B has no problem with the same subject: the path of the value and
    /// the text (<see cref="Diagnostic.Subject"/>). A problem of an element without an origin, for example in a whole
    /// file of the active mod, compares by its message.
    /// </summary>
    private static IEnumerable<Diagnostic> NewNameProblems(ThnScriptModel working, IReadOnlyList<Diagnostic> lower,
        IReadOnlyList<Diagnostic> current)
    {
        var left = lower.ToList();
        foreach (var problem in current)
        {
            var (kind, origin) = problem.Cutscene is { Kind: { } k, Index: >= 0 and var index } &&
                                 index < working.Elements(k).Count
                ? (k, working.Elements(k)[index].Origin)
                : (default(ThnElementKind?), -1);
            var match = origin >= 0
                ? left.FindIndex(p => p.Cutscene is { } at && at.Kind == kind && at.Index == origin && p.Subject == problem.Subject)
                : left.FindIndex(p => p.Message == problem.Message);
            if (match >= 0)
                left.RemoveAt(match);
            else
                yield return problem;
        }
    }

    /// <summary>The errors of a cutscene, with the W, the B and the game data that gave them, the problems of B, and
    /// all problems of W (see <see cref="CutsceneChecks"/>).</summary>
    private sealed record CutsceneCheckState(ThnScriptModel Working, ThnScriptModel? Base, SessionThnData Data,
        ThnCheckResult Lower, IReadOnlyList<Diagnostic> Errors, IReadOnlyList<Diagnostic> Checks)
    {
        /// <summary>The <see cref="CacheRevision"/> of the last call that found the game data the same.</summary>
        public int Revision { get; set; }
    }

    /// <summary>The INI lines of the edit view that name cutscenes. The scan reads each INI file of the edit view, so it
    /// runs once for each edit view, when a check first needs it or when <see cref="StartEditViewScan"/> starts it. The
    /// edit view changes only with a save. Waits for the scan when it runs.</summary>
    internal ThnReferences EditViewReferences => StartEditViewScan().GetAwaiter().GetResult();

    /// <summary>
    /// Starts the scan of <see cref="EditViewReferences"/> in a worker task, when it did not start for the edit view.
    /// The scan reads only the files of the edit view, with its own file system, as <see cref="CutsceneUses"/> does. The
    /// mission world starts it before it reads the names of the game data, so the scan runs during that read (see
    /// <see cref="MissionWorldInputs"/>).
    /// </summary>
    internal Task<ThnReferences> StartEditViewScan()
    {
        var view = EditView;
        if (editViewReferences is not { } known || !ReferenceEquals(known.View, view))
        {
            var files = view.CreateFileSystem();
            known = (view, Task.Run(() => ThnReferences.Scan(files)));
            editViewReferences = known;
        }
        return known.Scan;
    }

    /// <summary>
    /// The INI lines of W that name a script, in scan order (see <see cref="CutsceneReferences"/>): the room lines, the
    /// fidget lines, the mission lines and each other INI value that names the file. An unsaved line counts at once,
    /// and its undo removes it. <c>find_references</c>, <c>get_cutscene</c>, the Inspector, the Cutscenes tab and the
    /// cutscene picker read it, so they show the same lines. Empty when no line names the script.
    /// </summary>
    /// <param name="path">The install path of the script.</param>
    public IReadOnlyList<ThnReference> CutsceneUsedBy(string path) => CutsceneReferences.UsedBy(path);

    /// <summary>
    /// True when the game plays a script only in space, as W gives it (see <see cref="ThnReferences.OnlyInSpace(string)"/>).
    /// It reads <see cref="CutsceneReferences"/>, so an unsaved <c>Act_CallThorn</c> line counts at once, and the save
    /// gate gives the same result in one save and in two saves. <see cref="PlaysInSpace"/> is its sibling.
    /// </summary>
    /// <param name="except">An INI file whose lines do not count, or null. A base scene file names its cutscene, so the
    /// base scene checks leave out the lines of the base scene file itself.</param>
    internal bool PlaysOnlyInSpace(string path, string? except = null) =>
        ThnReferences.OnlyInSpace(CutsceneUsedBy(path)
            .Where(r => except == null || !VfsPath.Comparer.Equals(r.File, except)));

    /// <summary>
    /// The template and clip items whose answer the active mod makes other than Ready (see
    /// <see cref="SessionThnData.AnswerOf"/>). The active mod removes such an item, makes it unusable or breaks its
    /// model. Such an item can give an error in a cutscene that the active mod does not change.
    /// </summary>
    /// <remarks>
    /// <para>Only a change of the active mod gives such an answer. So the candidates are these names:</para>
    /// <list type="bullet">
    /// <item>The names that the active mod removes from the lists of the templates
    /// (<see cref="DataLists.Removed"/>).</item>
    /// <item>The entries of these lists that the search of the referrer errors visits
    /// (<see cref="DataLists.WalkedEntries"/>).</item>
    /// <item>The values of a values list, for example the rooms of petalDB, that the lower layer has and W does not
    /// have.</item>
    /// <item>The clips that the lower layer has and W does not have.</item>
    /// </list>
    /// <para>A candidate counts only when its answer for a kind of its list is not Ready and the active mod causes it.
    /// So a change that keeps each answer gives no item, for example new hit points for each ship.</para>
    /// <para>The session keeps the result for each <see cref="CacheRevision"/>. A save changes the number too. Empty
    /// without an active mod.</para>
    /// </remarks>
    internal IReadOnlyList<(ThnItemKind Kind, string Name)> BrokenCutsceneItems()
    {
        if (brokenCutsceneItems is { } known && known.Revision == CacheRevision)
            return known.Items;
        var items = new List<(ThnItemKind Kind, string Name)>();
        if (ActiveMod != null)
        {
            var seen = new HashSet<(ThnItemKind, string)>();
            void Consider(string list, string name)
            {
                foreach (var kind in ThnTemplateRules.CheckedKinds)
                {
                    if (ThnTemplateRules.ListsOf(kind).Contains(list, StringComparer.OrdinalIgnoreCase) &&
                        seen.Add((kind, name.ToLowerInvariant())) &&
                        SessionThnData.AnswerOf(this, kind, name) is
                            { State: not (null or ThnItemState.Ready), ByActiveMod: true })
                        items.Add((kind, name));
                }
            }

            foreach (var entry in Lists.Removed())
                Consider(entry.List, entry.Value);
            foreach (var (list, name) in Lists.WalkedEntries())
                Consider(list, name);
            foreach (var list in ThnTemplateRules.CheckedKinds.SelectMany(ThnTemplateRules.ListsOf)
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                foreach (var value in Lists.RemovedValues(list))
                    Consider(list, value);
            }
            foreach (var clip in Lists.RemovedClips())
                Consider(ThnTemplateRules.ListsOf(ThnItemKind.Animation)[0], clip);
        }
        brokenCutsceneItems = (CacheRevision, items);
        return items;
    }

    /// <summary>
    /// The cutscenes of the edit view whose checks use an item of <see cref="BrokenCutsceneItems"/>: a template or a
    /// clip that the checks read, of the same kind of item (see <see cref="ThnChecks.ItemUses"/>). They are install
    /// paths in normal form, in path order. A cutscene that the active mod does not change has the same script in W and
    /// in B. So only an answer that the active mod causes can give it an error (see <see cref="CutsceneErrors"/>). The
    /// result holds each such cutscene with an error. The index compares the names without letter case, so the caller
    /// checks each cutscene.
    /// </summary>
    /// <remarks>
    /// <para>The search uses the index of the cutscene uses (see <see cref="CutsceneUses"/>): one build for each edit
    /// view, in a worker task, which keeps the uses of each file by its content hash. The call waits for the build (see
    /// <see cref="CutsceneGateWaits"/>). The session keeps the result for each <see cref="CacheRevision"/>. Without an
    /// active mod or without a broken item, the result is empty and the call does not start the build.</para>
    /// <para>The index reads the globals that each script gives when it runs. So it also finds a template that a text
    /// script makes from parts.</para>
    /// <para>The Problems section of the Cutscene page reads <see cref="CutsceneErrors"/> in each frame. So
    /// <see cref="CutsceneErrors"/> and <see cref="CutsceneChecks"/> do not call this method.</para>
    /// </remarks>
    internal IReadOnlyList<string> ReferrerCutscenes()
    {
        if (referrerCutscenes is { } known && known.Revision == CacheRevision)
            return known.Paths;
        IReadOnlyList<string> paths = [];
        if (BrokenCutsceneItems() is { Count: > 0 } items)
        {
            ReferrerLookups++;
            paths = Uses.Using(items);
        }
        referrerCutscenes = (CacheRevision, paths);
        return paths;
    }

    /// <summary>The index of the items that the cutscenes of the edit view use (see <see cref="CutsceneUses"/>).</summary>
    internal CutsceneUses Uses => cutsceneUses ??= new CutsceneUses(this);

    /// <summary>Starts the build of the index of the cutscene uses in a worker task, when it does not run or exist. The
    /// hosts call it when a profile opens, so that the first save gate after a change that breaks an item does not wait.
    /// After a save, the session starts the build for the new edit view itself.</summary>
    public void StartCutsceneUses() => Uses.Start();

    /// <summary>
    /// True when the next save gate waits for the build of the index of the cutscene uses: a change of the active mod
    /// breaks an item, and the index of the edit view is not complete (see <see cref="ReferrerCutscenes"/>). The editor
    /// then shows a status line before the save and Play.
    /// </summary>
    public bool CutsceneGateWaits =>
        ActiveMod != null && !Uses.IsReady && referrerCutscenes?.Revision != CacheRevision &&
        BrokenCutsceneItems().Count > 0;

    /// <summary>The number of searches of <see cref="ReferrerCutscenes"/> in the index of the cutscene uses. A test
    /// reads it to check the cache.</summary>
    internal int ReferrerLookups { get; private set; }

    /// <summary>
    /// The cutscenes of W that can hold a name as a word, as install paths in normal form, each one time, in path
    /// order. These are the cutscenes of the edit view that hold the name (see <see cref="StoryMentions.Cutscenes"/>).
    /// The cutscenes with unsaved edits and the cutscenes that the active mod changes are in the result too. The word
    /// index reads only the edit view. So the cutscenes with unsaved edits come in addition, also a new cutscene and an
    /// edit of an open batch. A rename of an item reads them to find the templates that name the item (see
    /// <see cref="ItemEdits"/>).
    /// </summary>
    /// <remarks>The call waits for the word index, as <see cref="StoryMentions.Of"/> does.</remarks>
    internal IReadOnlyList<string> CutscenesThatCanName(string name) =>
        Mentions.Cutscenes(name)
            .Concat(cutscenes.Values.Where(d => d.State.Exists && d.State != d.Initial).Select(d => d.Path))
            .Concat(ActiveMod is { } active ? ChangedCutscenePaths(active) : [])
            .Select(p => VfsPath.Normalize(p) ?? p)
            .Distinct(VfsPath.Comparer)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The install paths of the cutscenes that the active mod changes, in normal form: the files that a
    /// command changed, and the patches and the whole files of the mod.</summary>
    private IEnumerable<string> ChangedCutscenePaths(Mod active) =>
        touched.Concat(active.Patches.Keys).Concat(active.Files.Keys).Select(p => VfsPath.Normalize(p) ?? p)
            .Where(p => p.EndsWith(".thn", StringComparison.OrdinalIgnoreCase)).Distinct(VfsPath.Comparer);

    /// <summary>
    /// The install paths of the cutscenes that the save gate reads, in normal form. Each path comes one time. The
    /// cutscenes that the active mod changes come first (see <see cref="ChangedCutscenePaths"/>), then the other
    /// cutscenes of <see cref="ReferrerCutscenes"/>.
    /// </summary>
    private IEnumerable<string> GatePaths(Mod active) =>
        ChangedCutscenePaths(active).Concat(ReferrerCutscenes()).Distinct(VfsPath.Comparer);

    /// <summary>
    /// The cutscenes whose errors the save gate gives (see <see cref="CutsceneGateErrors"/>), as install paths in
    /// normal form. These are the cutscenes that the active mod changes. They are also the cutscenes of the edit view
    /// that use an item that a change of the active mod removes or breaks (see <see cref="ReferrerCutscenes"/>). The
    /// editor can change each cutscene of the result. Empty without an active mod. An agent batch that changes an INI
    /// file compares their errors before and after the batch.
    /// </summary>
    internal IReadOnlyList<string> GateCutscenes() =>
        ActiveMod is { } active
            ? GatePaths(active)
                .Where(p => TryCutscene(p, out var document) && document is { ReadOnlyReason: null, State.Exists: true })
                .ToList()
            : [];

    /// <summary>
    /// The cutscene errors of the save gate: the errors of each cutscene of <see cref="GateCutscenes"/> (see
    /// <see cref="CutsceneErrors"/>). The gate reads the cutscenes that the active mod changes: the files that a
    /// command changed, and the patches and whole files of the mod. It also reads the cutscenes of the edit view that
    /// use an item that a change of the active mod removes or breaks. Examples are a retail cutscene, a cutscene of a
    /// lower mod and a cutscene that no INI line names. The game crashes or shows less when it plays such a cutscene,
    /// also when the active mod does not change its script.
    /// </summary>
    /// <remarks>
    /// <para>A cutscene that the editor cannot change, or a new cutscene that does not exist now, is not checked. A
    /// whole file of the active mod that does not evaluate is an error too. The engine reads it with the same Thorn VM
    /// and throws (ResourceLoadExtensions.cs:48-49, RoomGameplay.cs:851).</para>
    /// <para>The gate and the Problems section of the Cutscene page both read <see cref="CutsceneErrors"/>. So each
    /// error has the same text, place, source and origin in both.</para>
    /// </remarks>
    private IEnumerable<Diagnostic> CutsceneGateErrors(Mod active)
    {
        foreach (var path in GatePaths(active))
        {
            if (TryCutscene(path, out var document))
            {
                if (document is { ReadOnlyReason: null, State.Exists: true })
                {
                    foreach (var error in CutsceneErrors(path))
                        yield return error;
                }
            }
            else if (active.Files.ContainsKey(path))
            {
                yield return Diagnostic.Error(path, $"{CutsceneCrash} {CutsceneProblem(path)}") with
                {
                    Cutscene = new ThnLocation(path),
                    Origin = MessageOrigin.Mod(active.Id, ModEvidence.ActiveMod),
                };
            }
        }
    }

    /// <summary>The problems of the space checks of each cutscene that the active mod changes (see
    /// <see cref="SpaceGateProblems"/>), in the order of <see cref="ChangedCutscenePaths"/>.</summary>
    private IEnumerable<Diagnostic> SpaceCutsceneGateProblems(Mod active) =>
        ChangedCutscenePaths(active).SelectMany(path => SpaceGateProblems(path, true));

    /// <summary>The documents of the new cutscenes that the session has, also the absent ones. The list of the
    /// cutscenes reads their states.</summary>
    internal IEnumerable<ThnDocument> NewCutsceneDocuments => cutscenes.Values.Where(d => d.Kind == ThnFileKind.NewHere);

    /// <summary>
    /// The layer that gives a file of the edit view or a new file of W, for an entry of a files list. The active mod
    /// gives its whole file, and a new cutscene or a new whole INI file that is not saved yet, for example a new file of
    /// its folder or a new base scene file. Else the last lower mod with a whole file at the path gives the file, else
    /// the base data. A patch does not give the file.
    /// </summary>
    internal (ValueOrigin Origin, string? ModId, bool Unsaved) FileOrigin(string path)
    {
        var normal = VfsPath.Normalize(path) ?? path;
        if (ActiveMod is { } active)
        {
            if (active.Files.ContainsKey(normal))
                return (ValueOrigin.ActiveMod, active.Id, false);
            if (cutscenes.GetValueOrDefault(normal) is { Kind: ThnFileKind.NewHere, State.Exists: true } ||
                documents.GetValueOrDefault(normal) is { IsWholeFile: true, State.Exists: true })
                return (ValueOrigin.ActiveMod, active.Id, true);
        }
        return lower.LastOrDefault(m => m.Files.ContainsKey(normal)) is { } mod
            ? (ValueOrigin.LowerMod, mod.Id, false)
            : (ValueOrigin.Base, null, false);
    }

    /// <summary>The names of the THN environment, with their group and number.</summary>
    internal IReadOnlyDictionary<string, ThnSymbolInfo> ThnSymbols => thn.Symbols;

    /// <summary>The evaluator that runs the cutscene scripts of the session, for a Lua value text of an edit.</summary>
    internal IThnEvaluator ThnEvaluator => thn;

    /// <summary>The files of the lower layer, made at the first use.</summary>
    internal FileSystem LowerFiles => lowerFiles ??= lowerView.CreateFileSystem();

    /// <summary>Why the session cannot open a cutscene.</summary>
    internal string CutsceneProblem(string path) =>
        (VfsPath.Normalize(path) is { } normal ? cutsceneProblems.GetValueOrDefault(normal) : null) ?? NoCutscene(path);

    private static string NoCutscene(string path) => $"The edit view has no cutscene {path}.";

    /// <summary>
    /// The document of a new cutscene at a path: the document that the session has, or a new absent document (see
    /// <see cref="ThnDocument.New"/>). A new document removes the kept problem of the path, and the session takes the
    /// fingerprint of the path, as at the open of a cutscene. Else a look-up of the path before New cutscene, for
    /// example by the refusal check, would keep the problem, and the session would give no W after the command.
    /// </summary>
    private ThnDocument NewCutsceneDocument(string normal)
    {
        if (TryCutscene(normal, out var document))
            return document;
        cutsceneProblems.Remove(normal);
        inputs.Remember(normal, lower);
        document = ThnDocument.New(normal, thn);
        cutscenes[normal] = document;
        return document;
    }

    /// <summary>The document of a cutscene. Opens it at the first use. A path that does not open keeps its problem, so
    /// the session reads it once.</summary>
    private bool TryCutscene(string path, [NotNullWhen(true)] out ThnDocument? document)
    {
        document = null;
        // An install path is relative to the game folder, so the session refuses a drive, a ':' and a rooted path
        // (decision D763 of the MCP1 design).
        var normal = InstallPaths.TryParse(path);
        if (normal == null || !normal.EndsWith(".thn", StringComparison.OrdinalIgnoreCase))
            return false;
        if (cutscenes.TryGetValue(normal, out document))
            return true;
        if (cutsceneProblems.ContainsKey(normal))
            return false;
        // The session keeps the path in the letter case of the files, as for an INI file. So the first request does not
        // decide the letter case of the results, of the edited paths and of the recovery file.
        normal = LetterCaseOfFiles(normal);
        // The fingerprint first: a change after it shows at the save.
        inputs.Remember(normal, lower);
        byte[]? bytes;
        try
        {
            bytes = LowerFiles.FileExists(normal) ? LowerFiles.ReadAllBytes(normal) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            cutsceneProblems[normal] = e.Message;
            return false;
        }
        document = ThnDocument.Open(normal, bytes, ActiveMod, thn, out var problem);
        if (document == null)
        {
            cutsceneProblems[normal] = problem!;
            return false;
        }
        cutscenes[normal] = document;
        return true;
    }
}
