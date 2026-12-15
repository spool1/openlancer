using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Prefabs;

namespace OpenLancer.Data.Missions.Editing;

public sealed partial class MissionEditor
{
    /// <summary>The commit check of the open batch, or null.</summary>
    private (EditBatch Batch, BatchCheck Check)? current;

    /// <summary>The revision at the last change of the history that the editor saw.</summary>
    private long seenRevision;

    /// <summary>The result of each request, after its commit (section 4.4 of the M6b design).</summary>
    public event Action<MissionEditResult>? Applied;

    /// <summary>Each change of a mission script by the history: a request, an undo, a redo or a restore. It comes from
    /// <see cref="EditSession.Changed"/>. Each change of a mission list comes too, also when it changes the link of no
    /// script, because the link checks read the lists (see <see cref="LinkChecks"/>). Then the change has no
    /// versions.</summary>
    public event Action<MissionScriptsChange>? ScriptsChanged;

    /// <summary>Runs one command in the open batch of the caller, or in its own batch (section 4.0.4 of the M6b
    /// design).</summary>
    public MissionEditResult Apply(MissionCommand command, MissionEditOptions? options = null) =>
        Apply(new MissionBatch(command.HistoryLabel, [command]) { Options = options ?? MissionEditOptions.Default });

    /// <summary>
    /// Runs a batch in the open batch of the caller, or in its own batch (section 4.5 of the M6b design). A refusal of
    /// any command cancels the whole batch: nothing changes, and no history entry exists. In the batch of a caller, the
    /// caller commits, and the commit check of the layer runs then.
    /// </summary>
    public MissionEditResult Apply(MissionBatch batch) => Run(batch, preview: false);

    /// <summary>A preview: runs a batch, reports the result, and puts back the state before. No history entry. The
    /// revision and the script versions stay.</summary>
    public MissionEditResult Preview(MissionBatch batch) => Run(batch, preview: true);

    private MissionEditResult Run(MissionBatch batch, bool preview)
    {
        var open = session.OpenBatch;
        // A refusal in any step cancels the whole batch of the caller (section 4.0.4 of the M6b design, item 8).
        MissionEditResult Refuse(IReadOnlyList<EditError> errors)
        {
            open?.Cancel();
            return Refused(batch, errors);
        }

        if ((StateRefusal() ?? Refusal(batch)) is { } refusal)
            return Refuse([refusal]);
        if (open != null && preview)
            return Refuse([MissionErrors.BusyError() with
            {
                Message = "A batch is open, so the editor cannot show a preview now. Complete the batch, then try again.",
            }]);
        EditBatch editBatch;
        try
        {
            editBatch = open ?? session.BeginBatch(batch.EntryLabel, batch.Origin);
        }
        catch (ArgumentException e)
        {
            return Refused(batch, [new EditError(EditErrorKind.InvalidArgument, EditPlan.PlanRefused, e.Message)]);
        }
        catch (InvalidOperationException e)
        {
            return Refused(batch, [MissionErrors.NotEditableError(e.Message)]);
        }
        var check = CheckOf(editBatch);
        check.Join(batch.Options);
        var plan = new MissionPlanCommand(batch.EntryLabel, this, batch.Commands);
        try
        {
            editBatch.Run(plan);
        }
        catch (EditException e)
        {
            return Refused(batch, [e.Error]);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return Refused(batch, [new EditError(EditErrorKind.Refused, EditPlan.PlanRefused, e.Message)
            {
                Index = plan.FailedIndex >= 0 ? plan.FailedIndex : null,
            }]);
        }
        var draft = plan.Draft!;
        check.Add(draft, draft.ModTextBefore);
        var confirmations = Confirmations(draft, editBatch.Origin);
        if (confirmations.Count > 0 && !batch.Confirm && !preview)
        {
            editBatch.Cancel();
            return MissionEditResult.From(Part(draft)) with
            {
                Status = EditStatus.Refused,
                Label = batch.EntryLabel,
                Errors = confirmations,
                NeedsConfirmation = true,
                Revision = session.Revision,
                Summary = confirmations[0].Message,
            };
        }
        var inverse = InverseOf(draft);
        editBatch.Report(Part(draft));
        if (open != null)
        {
            // The caller commits. The layer gives its event after that commit.
            void Committed(EditResult result)
            {
                editBatch.Committed -= Committed;
                if (result.Status == EditStatus.Applied)
                    Applied?.Invoke(Final(result, draft, inverse));
            }
            editBatch.Committed += Committed;
            // With Confirm, the caller asks for the confirmations of the plan, so the result gives them as data.
            return MissionEditResult.From(Part(draft)) with
            {
                Label = batch.EntryLabel,
                Inverse = inverse,
                RowMoves = draft.RowMoves,
                Rows = draft.NetRows(),
                Revision = session.Revision,
                Asked = confirmations,
            };
        }
        var final = Final(preview ? editBatch.Preview() : editBatch.Commit(), draft, inverse);
        // A preview reports the result of the request (section 4.0.1 of the M6b design). So a preview of a batch that
        // needs a confirmation tells it, and why, and does not refuse.
        if (preview && confirmations.Count > 0 && !batch.Confirm && final.Status == EditStatus.Previewed)
            final = final with
            {
                NeedsConfirmation = true,
                Warnings = [.. final.Warnings, .. confirmations.Select(c => new Problem(DiagnosticSeverity.Warning, c.Message)
                {
                    Ref = c.Target,
                })],
            };
        if (final.Status == EditStatus.Applied)
            Applied?.Invoke(final);
        return final;
    }

    /// <summary>The confirmations that a batch needs (section 4.0.5 of the M6b design): those of its plan. An agent
    /// also confirms a delete or a rename that leaves "Missing" lines (decision D712 of the MCP1 design). The origin is
    /// the origin of the history entry, so an agent step in the batch of a caller asks too.</summary>
    private static List<EditError> Confirmations(MissionDraft draft, EditOrigin origin)
    {
        var result = draft.Confirmations.DistinctBy(c => (c.Detail, c.Message)).ToList();
        if (origin == EditOrigin.Agent && draft.Missing.Count > 0)
            result.Add(MissionErrors.MissingLinesError(draft.Missing.Count));
        return result;
    }

    /// <summary>The refusals of the state of the session before a batch runs: the session takes no edits, or a
    /// transaction is open (section 4.5 of the M6b design).</summary>
    private EditError? StateRefusal() =>
        session.ReadOnlyReason is { } reason ? MissionErrors.NotEditableError(reason)
        : session.InTransaction ? MissionErrors.BusyError()
        : null;

    /// <summary>The refusals of the guards of a batch: the expected revision or an expected script version differs
    /// (section 4.5 of the M6b design). A key of the versions that is not an install path refuses with
    /// <c>invalid_argument</c>, and a script that the edit view does not have with <c>not_found</c> (decision D763 of the
    /// MCP1 design).</summary>
    internal EditError? Refusal(MissionBatch batch)
    {
        if (session.RevisionGuard(batch.IfRevision) is { } stale)
            return stale;
        foreach (var (script, expected) in batch.ExpectVersions)
        {
            if (InstallPaths.Problem(script) is { } problem)
                return new EditError(EditErrorKind.InvalidArgument, InstallPaths.NotInstallPath, problem)
                {
                    Field = "expect_versions",
                };
            var path = InstallPaths.Parse(script);
            if (session.OpenDocument(path) is not { HoldsScript: true } document)
                return MissionErrors.ScriptNotFoundError(path) with { Field = "expect_versions" };
            if (Version(document.Path) != expected)
                return MissionErrors.ScriptChangedError(document.Path) with { Field = "expect_versions" };
        }
        return null;
    }

    private MissionEditResult Refused(MissionBatch batch, IReadOnlyList<EditError> errors) =>
        new(EditStatus.Refused)
        {
            Label = batch.EntryLabel,
            Errors = errors,
            Revision = session.Revision,
            Summary = errors.Count > 0 ? errors[0].Message : null,
        };

    /// <summary>The mission result of a commit or a preview, with the inverse and the versions of the touched
    /// scripts.</summary>
    private MissionEditResult Final(EditResult result, MissionDraft draft, MissionCommand? inverse)
    {
        var scripts = draft.Touched.Values.Where(IsScript).Select(d => d.Path);
        return MissionEditResult.From(result) with
        {
            Inverse = result.Status is EditStatus.Applied or EditStatus.Previewed ? inverse : null,
            RowMoves = result.Status is EditStatus.Applied or EditStatus.Previewed ? draft.RowMoves : [],
            Versions = scripts.ToDictionary(p => p, Version, VfsPath.Comparer),
            Summary = result.Status switch
            {
                EditStatus.Applied => $"The editor applied '{result.Label}'.",
                EditStatus.Previewed => $"The preview of '{result.Label}' changed nothing.",
                EditStatus.NoChange => $"'{result.Label}' changed nothing.",
                _ => result.Errors.Count > 0 ? result.Errors[0].Message : null,
            },
        };
    }

    /// <summary>The part of the result of the plan: the "Missing" lines, the notes and the warnings. It also gives the
    /// net adds, changes, deletes, renames and selection of the commands (see
    /// <see cref="MissionDraft.Parts"/>).</summary>
    private static EditResult Part(MissionDraft draft) => EditResult.Net(new EditResult(EditStatus.Applied)
    {
        Missing = draft.Missing,
        Notes = draft.Notes.Distinct().ToList(),
        Warnings = draft.Warnings,
    }, draft.Parts);

    /// <summary>
    /// The inverse of a batch (section 4.8 of the M6b design): a group of the inverses in reverse order, with a body
    /// guard for each section that the batch changed or added. The guard is the engine-form hash of the section in W
    /// after the batch (decision D666). The inverse holds no script version, so an edit of another section does not
    /// stop it.
    /// </summary>
    internal MissionCommand? InverseOf(MissionDraft draft)
    {
        if (draft.Inverses.Count == 0)
            return null;
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, before) in draft.Before)
        {
            var document = draft.Touched[path];
            if (!document.State.Exists)
                continue;
            var old = new HashSet<LibreLancer.Data.Ini.Section>(before.Working, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < document.Working.Count; i++)
            {
                if (!old.Contains(document.Working[i]))
                    bodies[ItemRefs.Canonical(session, new SectionRef(path, document.IdentityAt(i)))] =
                        SectionHash.Of(document.Working[i]);
            }
        }
        // A group of one command without body guards runs as its commands, so the inverse holds them directly.
        var commands = draft.Inverses.AsEnumerable().Reverse()
            .SelectMany(c => c is CommandGroup { ExpectBodies.Count: 0 } group ? group.Commands : [c]).ToList();
        return new CommandGroup(commands) { ExpectBodies = bodies };
    }

    private BatchCheck CheckOf(EditBatch batch)
    {
        if (current is var (known, check) && ReferenceEquals(known, batch) && batch.IsOpen)
            return check;
        var made = new BatchCheck(this, WorldNow(), LinkChecks());
        batch.AddCommitCheck(made);
        current = (batch, made);
        return made;
    }

    /// <summary>
    /// The mission scripts with an <c>Act_CallThorn</c> line of W that plays one of the cutscenes in space, in normal
    /// form. Each script comes one time. An edit of such a cutscene changes the facts that the lines read (see
    /// <see cref="EditSession.MissionCutsceneFacts"/>). So it changes the problems of these scripts.
    /// </summary>
    /// <param name="cutscenes">The install paths of the cutscenes.</param>
    public IReadOnlyList<string> ScriptsThatPlay(IEnumerable<string> cutscenes) =>
        cutscenes.SelectMany(session.CutsceneUsedBy).Where(Thn.ThnReferences.IsSpace)
            .Select(r => VfsPath.Normalize(r.File) ?? r.File).Distinct(VfsPath.Comparer).ToList();

    /// <summary>
    /// Notes each mission script that plays a cutscene in space, with its problems now, before a step of an open batch
    /// changes the cutscene. The commit check of the batch then gives the line problems that the step adds and removes,
    /// as the save gate gives them. An example is a delete of the MONITOR of the script. A script that a mission command
    /// of the batch touched before keeps its problems before the batch.
    /// </summary>
    /// <remarks>The step does not change the lines. So a new problem of such a script does not refuse the batch in strict
    /// mode. An edit of a cutscene also applies with its problems. When a mission command of the batch changes the
    /// script too, strict mode reads each new problem of the script.</remarks>
    /// <param name="batch">The open batch of the step.</param>
    /// <param name="cutscene">The install path of the cutscene.</param>
    internal void BeforeCutscene(EditBatch batch, string cutscene)
    {
        if (ScriptsThatPlay([cutscene]) is { Count: > 0 } players)
            CheckOf(batch).AddPlayers(players);
    }

    /// <summary>True for a document that is a mission script now, or that was one in this session. A new script has
    /// no sections after an undo of its create or after its delete, but its version still changes.</summary>
    private bool IsScript(EditDocument document) => document.HoldsScript || versions.ContainsKey(document.Path);

    /// <summary>The path of a file as the session stores it, when the file is a mission script now or was one in this
    /// session, else null. A result gives the versions of such files (section 4.2 of the M6b design).</summary>
    /// <param name="path">An install path in normal form, for example a path of <see cref="EditResult.Files"/>.</param>
    internal string? ScriptPathOf(string path) =>
        session.OpenedDocument(path) is { } document && IsScript(document) ? document.Path : null;

    /// <summary>Gives the new versions and the trigger renames of each change of the history (section 4.2 of the M6b
    /// design). A step of a transaction, a preview and a cancel do not change the revision, so they change no
    /// version. A change of a link in a mission list changes the version of the script of the link too, because the
    /// link is a part of the mission. A change of a list whose links name no script, for example a link to a script
    /// that does not exist, gives a change without versions.</summary>
    private void OnHistory(EditChange change)
    {
        if (session.Revision == seenRevision)
            return;
        seenRevision = session.Revision;
        var scripts = new HashSet<string>(VfsPath.Comparer);
        var lists = false;
        foreach (var path in change.Files)
        {
            if (session.OpenedDocument(path) is { } document && IsScript(document))
                scripts.Add(document.Path);
            else if (session.IsMissionList(path))
            {
                lists = true;
                scripts.UnionWith(LinkedScriptsChanged(path).Select(ScriptPathOf).OfType<string>());
            }
        }
        var changed = new Dictionary<string, long>(VfsPath.Comparer);
        foreach (var script in scripts)
        {
            versions[script] = Version(script) + 1;
            changed[script] = versions[script];
        }
        if (changed.Count == 0 && !lists)
            return;
        var renames = change.Renames
            .Where(r => MissionIndex.Is(r.From.Id.Type, "Trigger") && r.From.Id.Key != null && r.To.Id.Key != null)
            .Select(r => (new TriggerRef(r.From.Path, r.From.Id.Key!), new TriggerRef(r.To.Path, r.To.Id.Key!)))
            .ToList();
        ScriptsChanged?.Invoke(new MissionScriptsChange(changed, renames));
    }

    /// <summary>
    /// The scripts whose links a change of a mission list changed: the script of each link that is new, changed or gone
    /// since the last change of the list. Before the first change, the list has the links of its first state.
    /// </summary>
    /// <param name="path">The install path of the list.</param>
    private IEnumerable<string> LinkedScriptsChanged(string path)
    {
        if (session.OpenedDocument(path) is not { } list)
            return [];
        var before = listLinks.TryGetValue(list.Path, out var seen) ? seen : LinksByScript(list.Initial);
        var after = LinksByScript(list.State);
        listLinks[list.Path] = after;
        return before.Keys.Union(after.Keys, VfsPath.Comparer)
            .Where(s => before.GetValueOrDefault(s) != after.GetValueOrDefault(s)).ToList();
    }

    /// <summary>The text of the lines of the links of a state of a mission list, by the install path of their
    /// script.</summary>
    private Dictionary<string, string> LinksByScript(DocumentState state)
    {
        var result = new Dictionary<string, string>(VfsPath.Comparer);
        if (!state.Exists)
            return result;
        foreach (var section in state.Working.Where(s =>
                     s.Name.Equals(MissionListSection.Type, StringComparison.OrdinalIgnoreCase)))
        {
            var lines = MissionLinkLists.ListSection(section);
            if (lines.Value(MissionLinkFields.Keys.Script) is { } script && session.DataPath(script) is { } path)
                result[path] = result.GetValueOrDefault(path) + lines.Text;
        }
        return result;
    }

    /// <summary>The names of the game data now, for the problems before a batch or a transaction.</summary>
    internal MissionInputs WorldNow() => world.Inputs();

    /// <summary>
    /// The commit check of the mission part of a batch (section 4.5 of the M6b design): it builds the model of each
    /// touched script once, compares the problems with the problems before the batch by their subject with counts, and
    /// refuses a batch that adds an error in strict mode. A "Missing" line of a delete or a rename does not count. The
    /// check also compares the link checks of the session (see <see cref="LinkChecks"/>), so strict mode refuses a new
    /// error of a link too, for example a base that does not exist.
    /// </summary>
    /// <param name="before">The names of the game data before the batch. The problems before the batch use them, so a
    /// step that changes a file of the world does not make the editor analyze the states before again.</param>
    /// <param name="linksBefore">The problems of the link checks before the batch. The check compares the net result of
    /// the batch, so a step can fix a link problem that an earlier step of the batch made.</param>
    internal sealed class BatchCheck(MissionEditor editor, MissionInputs before, IReadOnlyList<MissionLinkCheck> linksBefore)
        : IBatchCheck
    {
        private readonly Dictionary<string, (EditDocument Document, DocumentState Before, IReadOnlyList<Diagnostic> Old)>
            scripts = new(VfsPath.Comparer);

        private readonly HashSet<string> gone = new(StringComparer.OrdinalIgnoreCase);
        private MissionEditOptions options = MissionEditOptions.Default;

        /// <summary>The scripts that the check reads only because they play a cutscene that the batch changes (see
        /// <see cref="AddPlayers"/>). No mission command of the batch changes them, so strict mode skips their
        /// problems.</summary>
        private readonly HashSet<string> played = new(VfsPath.Comparer);

        /// <summary>The state before the batch of each mission file that is not a script, for example the ship build
        /// file of a script. The problems of a script before the batch read these states (final finding 14 of
        /// MCP1-3).</summary>
        private readonly Dictionary<string, DocumentState> filesBefore = new(VfsPath.Comparer);

        /// <summary>The state before the batch of each mission list that the batch changes. A line of a list that names
        /// a removed link counts in strict mode only when the line is new (see <see cref="LeftMissing"/>).</summary>
        private readonly Dictionary<string, DocumentState> listsBefore = new(VfsPath.Comparer);

        public void Join(MissionEditOptions joined) => options = new MissionEditOptions(
            options.RejectNewErrors || joined.RejectNewErrors, options.RejectNewWarnings || joined.RejectNewWarnings);

        /// <param name="modText">Gives the text of each editor file of the active mod before the batch, so the problems
        /// before the batch have the prefab records and the prefabs before it.</param>
        public void Add(MissionDraft draft, Func<string, string?> modText)
        {
            var files = new List<string>();
            foreach (var (path, state) in draft.Before)
            {
                if (!editor.IsScript(draft.Touched[path]) && SectionKeys.IsMissionFile(path) && filesBefore.TryAdd(path, state))
                    files.Add(path);
                if (IsMissionList(path))
                    listsBefore.TryAdd(path, state);
            }
            // The problems of a script before the batch read its ship build file before the batch.
            var others = filesBefore.Count > 0 ? filesBefore : null;
            foreach (var (path, state) in draft.Before)
            {
                var document = draft.Touched[path];
                played.Remove(path);
                if (!editor.IsScript(document) || scripts.ContainsKey(path))
                    continue;
                var old = state.Exists ? editor.ModelOf(document, state, before, modText, others).Problems : [];
                scripts[path] = (document, state, old);
            }
            // A change of the ship build file of a script changes the problems of the script.
            foreach (var path in editor.ScriptPaths())
            {
                if (scripts.ContainsKey(path) || editor.session.ShipBuildFileOf(path) is not { } shipFile ||
                    !files.Contains(shipFile, VfsPath.Comparer) ||
                    editor.session.OpenDocument(path) is not { State.Exists: true } document || !editor.IsScript(document))
                    continue;
                scripts[document.Path] = (document, document.State,
                    editor.ModelOf(document, document.State, before, modText, others).Problems);
            }
            // A change of a graph file or of a prefab asset changes the prefab instances of a script without a change of
            // its lines, for example an unpack or a delete of a prefab (rules P01 to P03).
            foreach (var file in draft.ModBefore.Keys)
            {
                IEnumerable<string> touched = file.StartsWith(@"graphs\", StringComparison.OrdinalIgnoreCase)
                    ? [file[@"graphs\".Length..]]
                    : file.StartsWith(PrefabAsset.Folder, StringComparison.OrdinalIgnoreCase)
                        ? editor.InstancesOf(PrefabRef.ModOf(System.IO.Path.GetFileNameWithoutExtension(file))).Select(i => i.Script)
                        : [];
                foreach (var path in touched)
                {
                    if (editor.session.OpenDocument(path) is not { } document || !editor.IsScript(document) ||
                        scripts.ContainsKey(document.Path) || !document.State.Exists)
                        continue;
                    scripts[document.Path] = (document, document.State,
                        editor.ModelOf(document, document.State, before, modText).Problems);
                }
            }
            gone.UnionWith(draft.GoneNames);
        }

        /// <summary>Notes each mission script that plays a cutscene that the batch changes, with its problems now, when
        /// the check did not note it before (see <see cref="MissionEditor.BeforeCutscene"/>).</summary>
        /// <param name="paths">The install paths of the scripts, in normal form.</param>
        public void AddPlayers(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                if (scripts.ContainsKey(path) || editor.session.OpenDocument(path) is not { State.Exists: true } document ||
                    !editor.IsScript(document))
                    continue;
                scripts[document.Path] = (document, document.State,
                    editor.ModelOf(document, document.State, before).Problems);
                played.Add(document.Path);
            }
        }

        public EditResult Check(EditBatch batch) => Check();

        /// <summary>The new and the fixed problems of the touched scripts, and the errors of strict mode.</summary>
        public EditResult Check()
        {
            var added = new List<Problem>();
            var fixedProblems = new List<Problem>();
            var refusing = new List<Problem>();
            var exempted = new Dictionary<(string, SectionIdentity, string), int>();
            foreach (var (path, (document, _, old)) in scripts)
            {
                var now = document.State.Exists ? editor.ModelOf(document, document.State).Problems : [];
                var (plus, minus) = Compare(old, now);
                added.AddRange(plus.Select(p => ProblemOf(path, p)));
                fixedProblems.AddRange(minus.Select(p => ProblemOf(path, p)));
                refusing.AddRange(plus.Where(p => Counts(path, p, exempted)).Select(p => ProblemOf(path, p)));
            }
            // The link checks read the lists and more than one script, so the check compares them for the session.
            var linksNow = editor.LinkChecks();
            foreach (var check in Minus(linksNow, linksBefore, LinkKey))
            {
                var problem = ProblemOf(check);
                added.Add(problem);
                if (Refuses(check.Problem) && !LeftMissing(check.Problem))
                    refusing.Add(problem);
            }
            fixedProblems.AddRange(Minus(linksBefore, linksNow, LinkKey).Select(ProblemOf));
            var errors = refusing.Count > 0
                ? [MissionErrors.NewErrorsError(refusing.Count(p => p.Severity == DiagnosticSeverity.Error),
                    refusing.Count(p => p.Severity == DiagnosticSeverity.Warning), refusing[0].Message)]
                : new List<EditError>();
            return new EditResult(EditStatus.Applied)
            {
                NewProblems = added,
                FixedProblems = fixedProblems,
                Errors = errors,
            };
        }

        /// <summary>True when strict mode refuses a new problem of its severity.</summary>
        private bool Refuses(Diagnostic problem) =>
            problem.Severity == DiagnosticSeverity.Error && options.RejectNewErrors ||
            problem.Severity == DiagnosticSeverity.Warning && options.RejectNewWarnings;

        /// <summary>True when a new problem of a script refuses the batch in strict mode.</summary>
        /// <param name="exempted">The number of "Missing" lines that the check let through, by script, section and
        /// line.</param>
        private bool Counts(string path, Diagnostic problem, Dictionary<(string, SectionIdentity, string), int> exempted)
        {
            if (!Refuses(problem) || played.Contains(path))
                return false;
            // A "Missing" line of a delete or a rename is a line that was there before the batch and that names a name
            // that the batch took away (decision D81). A new line that names such a name counts.
            return !(problem.Rule is "M05" or "M06" or "M21" or "M22" or "M23" && problem.Subject is { } subject &&
                     gone.Any(n => subject.EndsWith("|" + n, StringComparison.OrdinalIgnoreCase)) &&
                     WasThere(path, problem, exempted));
        }

        /// <summary>
        /// True when a new problem of the link checks is a "Missing" line of a remove: an <c>after</c> line that was in
        /// its section before the batch and names a link that the batch took away (rule L04, decision D81). The plugin
        /// keeps the waiting link but never starts it, as a script line that names a deleted item does nothing. A new
        /// line that names such a link counts.
        /// </summary>
        private bool LeftMissing(Diagnostic problem)
        {
            if (problem is not { Rule: "L04", Target: { } target, Subject: { } subject } ||
                !string.Equals(problem.Key, MissionLinkFields.Keys.After, StringComparison.OrdinalIgnoreCase))
                return false;
            var name = subject[(subject.LastIndexOf('|') + 1)..];
            if (!gone.Contains(name))
                return false;
            // A list that the batch does not change has each of its lines from before the batch.
            if (!listsBefore.TryGetValue(target.Path, out var state))
                return true;
            var at = Array.IndexOf(SectionIdentity.Identify(state.Working), target.Id);
            return at >= 0 && state.Working[at].Any(e =>
                e.Name.Equals(MissionLinkFields.Keys.After, StringComparison.OrdinalIgnoreCase) &&
                string.Join(", ", MissionValues.TextsOf(e)).Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>True for the install path of a mission list: <c>ol_missions.ini</c> in the folder of a mod.</summary>
        private static bool IsMissionList(string path) =>
            System.IO.Path.GetFileName(path).Equals(LibreLancer.Data.Schema.MissionLists.MissionList.FileName,
                StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the line of a problem was in its section before the batch. The section had more lines with
        /// the same key and values than the check let through until now.</summary>
        private bool WasThere(string path, Diagnostic problem, Dictionary<(string, SectionIdentity, string), int> exempted)
        {
            var (document, state, _) = scripts[path];
            if (problem.Target is not { } target || problem.EntryIndex < 0 ||
                document.IndexOf(target.Id) is not (>= 0 and var at) || problem.EntryIndex >= document.Working[at].Count)
                return false;
            var line = LineDiff.Text(document.Working[at][problem.EntryIndex]);
            var old = Array.IndexOf(SectionIdentity.Identify(state.Working), target.Id);
            var before = old < 0 ? 0 : state.Working[old].Count(e => LineDiff.Text(e) == line);
            var key = (path, target.Id, line);
            var used = exempted.GetValueOrDefault(key);
            if (used >= before)
                return false;
            exempted[key] = used + 1;
            return true;
        }

        /// <summary>The problems that are new and the problems that went, by their subject with counts, as
        /// <see cref="MissionOrigins"/> compares them (review finding RB26).</summary>
        private static (List<Diagnostic> Added, List<Diagnostic> Fixed) Compare(IReadOnlyList<Diagnostic> before,
            IReadOnlyList<Diagnostic> after) => (Minus(after, before, Key), Minus(before, after, Key));

        private static string Key(Diagnostic problem) => problem.Subject ?? problem.Message;

        /// <summary>The key of a problem of the link checks: its script, its rule and its subject.</summary>
        private static string LinkKey(MissionLinkCheck check) =>
            $"{check.Script}|{check.Problem.Rule}|{Key(check.Problem)}";

        /// <summary>The problems of a list that the other list does not have, by their key with counts.</summary>
        private static List<T> Minus<T>(IReadOnlyList<T> list, IReadOnlyList<T> other, Func<T, string> key)
        {
            var counts = other.CountBy(key).ToDictionary(c => c.Key, c => c.Value);
            var result = new List<T>();
            foreach (var item in list)
            {
                var of = key(item);
                if (counts.TryGetValue(of, out var n) && n > 0)
                    counts[of] = n - 1;
                else
                    result.Add(item);
            }
            return result;
        }

        private Problem ProblemOf(string path, Diagnostic problem) => MissionQueries.ProblemOf(editor.session, path, problem);

        /// <summary>The problem of a link check. A problem of a link without a script path has the section of the link as
        /// its target, so its reference names the section.</summary>
        private Problem ProblemOf(MissionLinkCheck check) => ProblemOf(check.Script ?? "", check.Problem);
    }
}
