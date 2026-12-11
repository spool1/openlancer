using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Thn;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    /// <summary>The references of <see cref="CutsceneReferences"/>, for the edit view and the
    /// <see cref="CacheRevision"/> that gave them.</summary>
    private (ModOverlay View, int Revision, ThnReferences References)? cutsceneReferences;

    /// <summary>The space lines of <see cref="SpaceScenes"/>, for the edit view and the <see cref="CacheRevision"/>
    /// that gave them.</summary>
    private (ModOverlay View, int Revision, SpaceScenes Scenes)? spaceScenes;

    /// <summary>The facts of <see cref="MissionCutsceneFacts"/>, with the edit view, the last
    /// <see cref="CacheRevision"/> that read them and the inputs that gave them.</summary>
    private (ModOverlay View, int Revision, CutsceneFactsInputs Inputs,
        IReadOnlyDictionary<string, SpaceScriptFacts> Facts)? missionCutsceneFacts;

    /// <summary>The problems of <see cref="SpaceGateProblems"/> of each script, with the edit view, the
    /// <see cref="CacheRevision"/> and the W and B that gave them.</summary>
    private readonly Dictionary<string, (ModOverlay View, int Revision, ThnScriptModel Working, ThnScriptModel? Base,
        IReadOnlyList<Diagnostic> Problems)> spaceGateProblems = new(VfsPath.Comparer);

    /// <summary>The INI lines of the lower layer that name cutscenes (see <see cref="LowerCutsceneReferences"/>).</summary>
    private ThnReferences? lowerCutsceneReferences;

    /// <summary>The scripts of the lower layer that <see cref="ScriptOfLine"/> read without an open, by install path.
    /// Null for a script that the lower layer does not have or that the editor cannot read.</summary>
    private readonly Dictionary<string, ThnScriptModel?> lowerLineScripts = new(VfsPath.Comparer);

    /// <summary>The facts of the parts of each script, for the W that gave them. So an edit of one script does not read
    /// the other scripts again.</summary>
    private readonly Dictionary<string, (ThnScriptModel Script, SpaceScriptFacts Facts)> scriptFacts =
        new(VfsPath.Comparer);

    /// <summary>
    /// The INI lines of W that name cutscenes: the lines of the edit view (<see cref="EditViewReferences"/>), with the
    /// lines of W in place of the lines of each INI file that a command changed. The files of the open transaction or
    /// the open batch count too. A transaction or a batch adds its files to the files that a command changed only at
    /// its commit. The commit checks of a batch run before the commit. So the first agent INI edit of a session gives
    /// the same problems as the save gate. A file that W does not have, for example after the undo of a new file, has
    /// no lines.
    /// </summary>
    /// <remarks>The rooms join again over the changed files (see <see cref="ThnReferences.With"/>). So a new
    /// <c>[Base]</c>, base file or room file gives the rooms of its scripts at once. The session makes the references
    /// once for each <see cref="CacheRevision"/>. When the changed files give the same lines as at the revision before,
    /// the session keeps the references of that revision. So a mission edit that names no script reads only the
    /// changed files again.</remarks>
    public ThnReferences CutsceneReferences
    {
        get
        {
            var view = EditView;
            if (cutsceneReferences is not { } known || known.Revision != CacheRevision || !ReferenceEquals(known.View, view))
            {
                var files = CutsceneLineFiles().Order(StringComparer.OrdinalIgnoreCase);
                // An edit that changes no line that names a script keeps the references of the revision before it.
                var previous = cutsceneReferences is { } old && ReferenceEquals(old.View, view) ? old.References : null;
                var references = EditViewReferences.With(files.Select(file => (file, CutsceneLinesOf(file))), previous);
                known = (view, CacheRevision, references);
                cutsceneReferences = known;
            }
            return known.References;
        }
    }

    /// <summary>The INI files whose lines of W take the place of the lines of the edit view in
    /// <see cref="CutsceneReferences"/>. These are the files that a command changed, and the files of the open
    /// transaction or the open batch. Each file comes one time.</summary>
    private IEnumerable<string> CutsceneLineFiles() =>
        touched.Concat(OpenPaths).Where(p => p.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
            .Distinct(VfsPath.Comparer);

    /// <summary>The sections of W of an INI file of <see cref="CutsceneLineFiles"/>. A file that W does not have has no
    /// sections.</summary>
    private IReadOnlyList<Section> CutsceneLinesOf(string file) =>
        documents.GetValueOrDefault(file) is { State.Exists: true } document ? document.Working : [];

    /// <summary>
    /// True when an <c>Act_CallThorn</c> line of W names the script, so a mission plays it in space. A room can play it
    /// too. An unsaved line counts at once, and its undo removes it. <see cref="PlaysOnlyInSpace"/> is its sibling.
    /// </summary>
    /// <param name="path">The install path of the script.</param>
    public bool PlaysInSpace(string path) => CutsceneReferences.PlaysInSpace(path);

    /// <summary>
    /// The kind of a cutscene script as W gives it (see <see cref="ThnTemplates.KindOf"/>): space when an entity of
    /// the script has the user property <c>main_object</c>, or when an <c>Act_CallThorn</c> line of W names the
    /// script. A new CAMERA of a space script gets the space lens.
    /// </summary>
    /// <param name="path">The install path of the script.</param>
    public ThnScriptKind CutsceneScriptKind(string path) => ThnTemplates.KindOf(Cutscene(path), PlaysInSpace(path));

    /// <summary>
    /// The problems of the space checks of a script in W (see <see cref="SpaceCutsceneChecks.Check"/>), for a script of
    /// the kind space (see <see cref="CutsceneScriptKind"/>). The script plays only in space when no INI line of W
    /// names it, other than an <c>Act_CallThorn</c> line. So a new space script plays only in space before its mission
    /// line exists. Empty for a room script, and for a script that the editor cannot read.
    /// </summary>
    /// <param name="path">The install path of the script.</param>
    public IReadOnlyList<Diagnostic> SpaceScriptProblems(string path) =>
        Cutscene(path) is { } script && ThnTemplates.KindOf(script, PlaysInSpace(path)) == ThnScriptKind.Space
            ? SpaceChecksOf(path, script, CutsceneReferences)
            : [];

    /// <summary>
    /// The problems of the space checks of a script that the save gate gives (rule 7 of the shared rules of the 1.0
    /// content scope): the problems of <see cref="SpaceScriptProblems"/> of a script that the active mod adds or
    /// changes. The gate gives them after the voice checks, as its last layer. <see cref="SpaceCutsceneChecks.NoViewRule"/>
    /// is an error, so it stops the save. The other rules are warnings.
    /// </summary>
    /// <remarks>
    /// <para>The active mod changes a script with a new script, a whole file, a patch or an edit (see
    /// <see cref="ChangedCutscenePaths"/>). A script of the lower layer gives no problem here, and neither does a
    /// script that the editor cannot change. The mission checks give the same texts on each <c>Act_CallThorn</c> line
    /// that names a script of the active mod.</para>
    /// <para>A problem that B has too, with the same rule and text, is a problem of the base game when no lower mod
    /// adds or changes the script. It becomes a warning with the origin base game (see <see cref="BaseGameWarning"/>).
    /// B reads the INI lines of the lower layer (see <see cref="LowerCutsceneReferences"/>). So when a line of the
    /// active mod makes a script of the base game play in space, its problems stay problems of the active mod.</para>
    /// <para>The Problems section of the Cutscene page reads the problems in each frame (see
    /// <see cref="CutsceneGateProblems"/>). So the session keeps them for each <see cref="CacheRevision"/>.</para>
    /// </remarks>
    /// <param name="path">The install path of the script.</param>
    public IReadOnlyList<Diagnostic> SpaceGateProblems(string path) => SpaceGateProblems(path, null);

    /// <inheritdoc cref="SpaceGateProblems(string)"/>
    /// <param name="changed">True when the caller knows that the active mod changes the script. Null to find
    /// it.</param>
    private IReadOnlyList<Diagnostic> SpaceGateProblems(string path, bool? changed)
    {
        if (ActiveMod is not { } active || !TryCutscene(path, out var document) ||
            document is not { ReadOnlyReason: null, State.Exists: true })
            return [];
        var view = EditView;
        if (spaceGateProblems.GetValueOrDefault(document.Path) is var (knownView, revision, working, lowerScript, known) &&
            ReferenceEquals(knownView, view) && revision == CacheRevision && ReferenceEquals(working, document.Working) &&
            ReferenceEquals(lowerScript, document.Base))
            return known;
        // The active mod changes the script, so it causes each problem that B does not have.
        var origin = MessageOrigin.Mod(active.Id, ModEvidence.ActiveMod);
        var problems = changed ?? ChangedCutscenePaths(active).Contains(document.Path, VfsPath.Comparer)
            ? SpaceScriptProblems(document.Path).Select(p => p with { Origin = origin }).ToList()
            : [];
        if (problems.Count > 0 && document.Base is { } lower && !CutsceneSource(document.Path).ChangedByLowerMod &&
            ThnTemplates.KindOf(lower, LowerCutsceneReferences.PlaysInSpace(document.Path)) == ThnScriptKind.Space)
        {
            var baseGame = SpaceChecksOf(document.Path, lower, LowerCutsceneReferences)
                .Select(p => (p.Rule, p.Message)).ToList();
            problems = problems.Select(p => baseGame.Remove((p.Rule, p.Message)) ? BaseGameWarning(p) : p).ToList();
        }
        spaceGateProblems[document.Path] = (view, CacheRevision, document.Working, document.Base, problems);
        return problems;
    }

    /// <summary>
    /// The problems of a cutscene that the save gate gives: the errors of <see cref="CutsceneErrors"/>, then the
    /// problems of <see cref="SpaceGateProblems"/>. The Problems section of the Cutscene page and the tool
    /// <c>check</c> with the scope cutscene read them, so they show the texts of the gate. Empty when the session has no
    /// W of the cutscene.
    /// </summary>
    /// <param name="path">The install path of the cutscene.</param>
    public IReadOnlyList<Diagnostic> CutsceneGateProblems(string path)
    {
        var errors = CutsceneErrors(path);
        var space = SpaceGateProblems(path);
        return space.Count == 0 ? errors : [.. errors, .. space];
    }

    /// <summary>The problems of the space checks of a script of the kind space (see
    /// <see cref="SpaceCutsceneChecks.Check"/>). The script plays only in space when no INI line names it, other than
    /// an <c>Act_CallThorn</c> line.</summary>
    /// <param name="path">The install path of the script.</param>
    /// <param name="script">W or B of the script.</param>
    /// <param name="references">The INI lines of the same layer as the script.</param>
    private IReadOnlyList<Diagnostic> SpaceChecksOf(string path, ThnScriptModel script, ThnReferences references)
    {
        var uses = references.UsedBy(path);
        return SpaceCutsceneChecks.Check(path, script, ThnSymbols, uses.Count == 0 || ThnReferences.OnlyInSpace(uses));
    }

    /// <summary>The INI lines of the lower layer that name cutscenes, for the base-game rule of
    /// <see cref="SpaceGateProblems"/>. The scan reads each INI file of the lower layer. So it runs once for each
    /// session, when a problem of the space checks first needs it. The lower layer does not change in a
    /// session.</summary>
    private ThnReferences LowerCutsceneReferences => lowerCutsceneReferences ??= ThnReferences.Scan(LowerFiles);

    /// <summary>
    /// The facts of each cutscene script that an <c>Act_CallThorn</c> line of W names, by install path, for the script
    /// checks of the mission lines (see <see cref="MissionWorld.CutsceneOf"/>). The lines come from
    /// <see cref="CutsceneReferences"/>, so an unsaved line counts at once. The scripts come from W, so a new cutscene
    /// before its save and an unsaved edit of a script count too. A script that the edit view does not have gets no
    /// facts. The session makes the facts again only when an input of the facts changes (see
    /// <see cref="CutsceneFactsInputs"/>). So a mission edit that changes no line that names a script keeps the facts.
    /// The session gives the same instance while the facts stay the same, so the mission world stays (see
    /// <see cref="SessionMissionWorld"/>). An edit that changes the facts gives a new mission world, so the mission
    /// checks run again. The facts open no cutscene that the session did not open (see <see cref="ScriptOfLine"/>).
    /// </summary>
    internal IReadOnlyDictionary<string, SpaceScriptFacts> MissionCutsceneFacts
    {
        get
        {
            var view = EditView;
            if (missionCutsceneFacts is { } known && ReferenceEquals(known.View, view))
            {
                if (known.Revision == CacheRevision)
                    return known.Facts;
                if (known.Inputs.Keep(this))
                {
                    missionCutsceneFacts = (view, CacheRevision, known.Inputs, known.Facts);
                    return known.Facts;
                }
            }
            MissionCutsceneFactsBuilds++;
            var references = CutsceneReferences;
            var own = OwnCutscenePaths();
            var facts = new Dictionary<string, SpaceScriptFacts>(VfsPath.Comparer);
            foreach (var path in references.Paths.Where(references.PlaysInSpace))
            {
                if (ScriptOfLine(path) is not { } script)
                    continue;
                if (!scriptFacts.TryGetValue(path, out var parts) || !ReferenceEquals(parts.Script, script))
                    scriptFacts[path] = parts = (script, SpaceScriptFacts.Of(script, ThnSymbols));
                facts[path] = parts.Facts with { OnlyInSpace = references.OnlyInSpace(path), OwnLayer = own.Contains(path) };
            }
            IReadOnlyDictionary<string, SpaceScriptFacts> kept =
                missionCutsceneFacts is { } old && SameFacts(old.Facts, facts) ? old.Facts : facts;
            // The scripts of the lines can open cutscene documents, so the inputs come after them.
            missionCutsceneFacts = (view, CacheRevision, new CutsceneFactsInputs(this, own), kept);
            return kept;
        }
    }

    /// <summary>The number of times that the session made <see cref="MissionCutsceneFacts"/>. A test reads it to check
    /// the cache.</summary>
    internal int MissionCutsceneFactsBuilds { get; private set; }

    /// <summary>The cutscenes that the active mod changes (see <see cref="ChangedCutscenePaths"/>). Empty without an
    /// active mod.</summary>
    private HashSet<string> OwnCutscenePaths() =>
        ActiveMod is { } active ? ChangedCutscenePaths(active).ToHashSet(VfsPath.Comparer) : [];

    /// <summary>
    /// The inputs of <see cref="MissionCutsceneFacts"/> in W, other than the edit view. These are the sections of each
    /// INI file of <see cref="CutsceneLineFiles"/>, the state of each cutscene document, and the cutscenes that the
    /// active mod changes. The scripts of the lower layer and the THN symbols do not change in a session.
    /// </summary>
    private sealed class CutsceneFactsInputs
    {
        private readonly Dictionary<string, IReadOnlyList<Section>> lines = new(VfsPath.Comparer);
        private readonly Dictionary<string, ThnDocumentState> scripts = new(VfsPath.Comparer);
        private readonly HashSet<string> own;

        /// <summary>Takes the inputs of the facts from W now.</summary>
        /// <param name="session">The session of W.</param>
        /// <param name="own">The cutscenes that the active mod changes now (see
        /// <see cref="OwnCutscenePaths"/>).</param>
        public CutsceneFactsInputs(EditSession session, HashSet<string> own)
        {
            this.own = own;
            foreach (var file in session.CutsceneLineFiles())
                lines[file] = session.CutsceneLinesOf(file);
            foreach (var (path, document) in session.cutscenes)
                scripts[path] = document.State;
        }

        /// <summary>
        /// True when W now gives the same facts as these inputs. Each cutscene document has the same state, and the
        /// active mod changes the same cutscenes. The same INI files give each script the same space uses (see
        /// <see cref="ThnReferences.SameSpaceUses"/>). The inputs then take the sections of W now, so the next check
        /// reads only the sections of the next edit.
        /// </summary>
        /// <param name="session">The session of W.</param>
        public bool Keep(EditSession session)
        {
            if (session.cutscenes.Count != scripts.Count || !own.SetEquals(session.OwnCutscenePaths()))
                return false;
            foreach (var (path, document) in session.cutscenes)
            {
                if (!scripts.TryGetValue(path, out var state) || !ReferenceEquals(state, document.State))
                    return false;
            }
            var files = session.CutsceneLineFiles().ToList();
            if (files.Count != lines.Count)
                return false;
            var now = new List<(string File, IReadOnlyList<Section> Sections)>(files.Count);
            foreach (var file in files)
            {
                var sections = session.CutsceneLinesOf(file);
                if (!lines.TryGetValue(file, out var before) || !ThnReferences.SameSpaceUses(before, sections))
                    return false;
                now.Add((file, sections));
            }
            foreach (var (file, sections) in now)
                lines[file] = sections;
            return true;
        }
    }

    /// <summary>
    /// W of a script that a mission line names, for its facts. A script that the session opened, or that the active mod
    /// adds or changes, comes from its document. Each other script has no edit, so W is the script of the lower layer.
    /// The session reads it without an open, and keeps it, because the lower layer does not change in a session. So a
    /// mission check after an edit of a ship does not open each space cutscene of the game, and the save does not
    /// watch these files.
    /// </summary>
    /// <param name="path">The install path of the script.</param>
    private ThnScriptModel? ScriptOfLine(string path)
    {
        if (InstallPaths.TryParse(path) is not { } normal || cutscenes.ContainsKey(normal) ||
            ActiveMod is { } active && (active.Files.ContainsKey(normal) || active.Patches.ContainsKey(normal)))
            return Cutscene(path);
        if (lowerLineScripts.TryGetValue(normal, out var kept))
            return kept;
        ThnScriptModel? script = null;
        try
        {
            if (LowerFiles.FileExists(normal))
                script = ThnScriptModel.From(thn.Evaluate(LowerFiles.ReadAllBytes(normal), normal), ThnElementId.Counter());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ThnEvaluationException or
                                      FormatException)
        {
            // The open of the script gives the same problem, so the line check of the file tells it.
        }
        lowerLineScripts[normal] = script;
        return script;
    }

    private static bool SameFacts(IReadOnlyDictionary<string, SpaceScriptFacts> a, IReadOnlyDictionary<string, SpaceScriptFacts> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var facts) && facts.Equals(p.Value));

    /// <summary>
    /// The space lines of W (see <see cref="Thn.SpaceScenes"/>). The lines come from <see cref="CutsceneReferences"/>,
    /// the mission files from W (see <see cref="WorkingSections"/>) and the facts from W (see
    /// <see cref="SpaceFacts.From(EditSession)"/>). So an unsaved line, a new system, a new base and an unsaved object
    /// of a new system file count at once. <c>SpaceScenes.Of(path)</c> gives the space uses of a script. The session
    /// makes the space lines once for each <see cref="CacheRevision"/>, and they read each mission file and each script
    /// once. A caller must not keep the object across a change of W. The object keeps the references of the line, but
    /// it reads a mission file at its first use, so after a change the old place of a line can point to another line.
    /// Read this property again after each change.
    /// </summary>
    public SpaceScenes SpaceScenes
    {
        get
        {
            var view = EditView;
            if (spaceScenes is not { } known || known.Revision != CacheRevision || !ReferenceEquals(known.View, view))
            {
                known = (view, CacheRevision, new SpaceScenes(WorkingSections, CutsceneReferences, SpaceFacts.From(this)));
                spaceScenes = known;
            }
            return known.Scenes;
        }
    }
}
