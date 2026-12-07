using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;

namespace OpenLancer.Studio.Commands;

/// <summary>The plan of a rename or a delete of new cutscene files (see <see cref="CutsceneFiles"/>).</summary>
public sealed class CutsceneFilePlan : EditPlan
{
    internal CutsceneFilePlan(string label) : base(label)
    {
    }

    /// <summary>The install paths of the scripts that the command moves or deletes, in the form that the session stores,
    /// each one time. Empty when the plan refuses.</summary>
    public IReadOnlyList<string> Scripts { get; private set; } = [];

    /// <summary>The install path of the script after a rename. Null for a delete and when the plan refuses.</summary>
    public string? NewPath { get; private set; }

    /// <summary>Gives the plan its scripts and its session command.</summary>
    internal CutsceneFilePlan Ready(IReadOnlyList<string> scripts, string? newPath, EditCommand command)
    {
        Scripts = scripts;
        NewPath = newPath;
        Command = command;
        return this;
    }

    /// <summary>Makes the plan a plan that cannot run, with the reason.</summary>
    /// <param name="path">The install path of the script that the refusal is about, or empty.</param>
    /// <param name="message">Why the edit cannot run, in the strict form of Simplified Technical English.</param>
    /// <param name="detail">The detail code of the error of the refusal, or null for
    /// <see cref="EditPlan.PlanRefused"/>.</param>
    internal CutsceneFilePlan Refuse(string path, string message, string? detail = null)
    {
        Refusals = [Diagnostic.Error(path, message) with { Rule = detail }];
        return this;
    }
}

/// <summary>
/// The rename and the delete of a new cutscene file of the active mod (section C.7 of the space cutscene design, owner
/// decision O5). Only a script with the state "New here" can change its name or go. A retail script, a patch and a
/// script of a lower mod refuse with <see cref="NotNewCutscene"/>.
/// </summary>
/// <remarks>
/// <para>Unity is the model: a rename of an asset keeps its references, and a delete leaves "Missing" references. Both
/// read the lines of W that name the script, also the unsaved lines, as <c>find_references</c> does. These are the INI
/// lines of <see cref="EditSession.CutsceneUsedBy"/> outside the mission files and the mission lines of
/// <see cref="MissionReferences.CutsceneKinds"/>. The room lines get their rule from the data list
/// <c>cutscene</c> (see <see cref="DataLists.ReferencesTo"/>).</para>
/// <para>Each plan is one entry of the edit history, so one undo takes back the files and the lines.</para>
/// </remarks>
public static class CutsceneFiles
{
    /// <summary>The detail code of a rename or a delete of a script that the active mod does not add.</summary>
    public const string NotNewCutscene = "NotNewCutscene";

    /// <summary>The data list of the cutscene scripts. The room lines name a script through it.</summary>
    private const string CutsceneList = "cutscene";

    /// <summary>The text of a line of the lower layer that keeps the old path of a renamed script.</summary>
    private const string LowerLine = "The active mod does not change a line of the lower layer, so this line keeps the " +
                                     "old path. The game does not find the cutscene of this line.";

    /// <summary>
    /// Plans a new name of a new cutscene of the active mod, as one entry of the edit history: "Rename cutscene
    /// &lt;old&gt; to &lt;new&gt;". The script moves to the new name in its folder (see
    /// <see cref="ThnEdits.MoveCutscene"/>).
    /// </summary>
    /// <remarks>
    /// <para>Each line of the active mod that names the script in any spelling of its path gets the new path in the same
    /// entry. A mission line changes through the mission commands, and another INI line through
    /// <see cref="EditCommand.SetValueAt"/>. A line of the lower layer, and a line that the editor cannot change, keep
    /// the old path and show "Missing". Then the rename needs a confirmation.</para>
    /// <para>The new path must be a path of a new cutscene (see <see cref="ThnEdits.NewCutsceneRefusal"/>). A space
    /// script must also fit the path buffer of a mission line (rule M12).</para>
    /// </remarks>
    /// <param name="path">The install path of the script.</param>
    /// <param name="newName">The new file name without <c>.thn</c>.</param>
    public static CutsceneFilePlan Rename(EditSession session, string path, string newName)
    {
        var name = newName.Trim();
        var plan = new CutsceneFilePlan($"Rename cutscene to {name}");
        if (Lock(session, path) is { } locked)
            return plan.Refuse(path, locked.Message, locked.Detail);
        var old = session.CutscenePath(path)!;
        var oldName = System.IO.Path.GetFileNameWithoutExtension(old);
        plan.Label = $"Rename cutscene {oldName} to {name}";
        if (oldName.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return plan.Refuse(old, $"The new name {name} must differ from {oldName} in more than letter case. The game " +
                                    "finds the file without letter case.", MissionErrors.NameInvalid);
        }
        var target = $@"{VfsPath.Parent(old)}\{name}.thn";
        if (ThnEdits.NewCutsceneProblem(session, target) is { } problem)
            return plan.Refuse(old, problem.Message, problem.Detail);
        var value = ContentPaths.DataValue(target)!;
        var buffer = MissionSchema.Retail.Buffers["cutscenePath"];
        if (session.CutsceneScriptKind(old) == ThnScriptKind.Space && value.Length > buffer.Max)
            return plan.Refuse(old, MissionChecks.BufferMessage(buffer, value), CutsceneCommands.PathLength);

        var commands = new List<EditCommand> { ThnEdits.MoveCutscene(old, target) };
        var changes = new List<SectionRef>();
        var missing = new List<MissingReference>();
        var warnings = new List<Diagnostic>();
        foreach (var line in IniLines(session, old))
        {
            if (KeptReason(line.Document, line.Index, line.Key, line.KeyLine, line.ValueIndex, old) is { } reason)
            {
                Keep(line, reason, missing, warnings);
                continue;
            }
            commands.Add(EditCommand.SetValueAt(line.Section, line.Key, line.KeyLine, line.ValueIndex,
                new StringValue(value)));
            if (!changes.Contains(line.Section))
                changes.Add(line.Section);
        }
        var missionCommands = new List<MissionCommand>();
        var missionMissing = new List<ResultMissing>();
        foreach (var (use, document, index) in MissionUses(session, old))
        {
            var keyLine = document.Working[index].Take(use.Row).Count(e => SameKey(e.Name, use.Key));
            if (KeptReason(document, index, use.Key, keyLine, use.Value, old) is { } reason)
            {
                missionMissing.Add(new ResultMissing(ItemRefs.Canonical(session, use.Section), use.Key, reason, true));
                continue;
            }
            missionCommands.Add(new SetLineValue(new RowRef(new ItemRef(use.Script, use.Section.Id), use.Row)
            {
                ExpectKey = use.Key,
            }, MissionValue.Of(value)) { Index = use.Value });
            if (!changes.Contains(use.Section))
                changes.Add(use.Section);
        }
        if (missionCommands.Count > 0)
            commands.Add(new MissionPlanCommand($"Rename {oldName} to {name} in the missions", session.Missions, missionCommands));

        plan.Changes = changes;
        plan.Missing = missing;
        plan.MissionMissing = missionMissing;
        plan.Warnings = warnings;
        plan.NeedsConfirmation = missing.Count > 0 || missionMissing.Count > 0 || warnings.Count > 0;
        return plan.Ready([old], target, EditCommand.Group(plan.Label, commands, session.Snapshot()));
    }

    /// <summary>
    /// Plans the delete of new cutscenes of the active mod, as one entry of the edit history. Its label is "Delete
    /// cutscene &lt;name&gt;", with "and n more" for more scripts. A save deletes the file of each script (see
    /// <see cref="ThnEdits.DeleteCutscene"/>).
    /// </summary>
    /// <remarks>Each line that names a script that goes keeps the path and shows "Missing", as a reference to a deleted
    /// asset does in Unity. The list check stops the save at a room line, and the mission checks stop it at a mission
    /// line. A line without a rule of the data lists gets a warning. A delete with such lines needs a
    /// confirmation.</remarks>
    /// <param name="paths">The install paths of the scripts.</param>
    public static CutsceneFilePlan Delete(EditSession session, IReadOnlyList<string> paths)
    {
        var plan = new CutsceneFilePlan("Delete");
        if (paths.Count == 0)
            return plan.Refuse("", "Name at least one cutscene to delete.");
        var scripts = new List<string>();
        foreach (var path in paths)
        {
            if (Lock(session, path) is { } locked)
                return plan.Refuse(path, locked.Message, locked.Detail);
            var script = session.CutscenePath(path)!;
            if (!scripts.Contains(script, VfsPath.Comparer))
                scripts.Add(script);
        }
        var names = scripts.Select(System.IO.Path.GetFileNameWithoutExtension).ToList();
        plan.Label = $"Delete cutscene {names[0]}" + (names.Count > 1 ? $" and {names.Count - 1} more" : "");

        var missing = new List<MissingReference>();
        var warnings = new List<Diagnostic>();
        var missionMissing = new List<ResultMissing>();
        foreach (var script in scripts)
        {
            foreach (var line in IniLines(session, script))
                Gone(line, missing, warnings);
            missionMissing.AddRange(MissionUses(session, script).Select(u => new ResultMissing(
                ItemRefs.Canonical(session, u.Use.Section), u.Use.Key, GoneConsequence(u.Use.Key), true)));
        }

        plan.Missing = missing;
        plan.MissionMissing = missionMissing.Distinct().ToList();
        plan.Warnings = warnings;
        plan.NeedsConfirmation = missing.Count > 0 || missionMissing.Count > 0 || warnings.Count > 0;
        return plan.Ready(scripts, null,
            EditCommand.Group(plan.Label, scripts.Select(ThnEdits.DeleteCutscene).ToList(), session.Snapshot()));
    }

    /// <summary>
    /// Why the editor cannot rename or delete a script, with the detail code of the refusal, or null. The session must
    /// have an active mod and must take edits. The script must exist and have the state "New here".
    /// </summary>
    /// <param name="path">The install path of the script.</param>
    internal static (string Message, string? Detail)? Lock(EditSession session, string path)
    {
        if (session.ActiveMod == null)
            return (ThnEdits.NoActiveMod, MissionErrors.NotEditable);
        if (session.CutsceneReadOnlyReason(path) is { } reason)
            return (reason, null);
        if (session.CutsceneKind(path) == ThnFileKind.NewHere)
            return null;
        var source = session.CutsceneSource(path);
        return ($"The editor renames and deletes only a new cutscene of the active mod. The state of this cutscene is " +
                $"'{CutsceneCatalog.StateText(source)}'." +
                (source.Kind == ThnFileKind.PatchedHere ? " Use Revert to remove the patch of the active mod." : ""),
            NotNewCutscene);
    }

    /// <summary>An INI line outside the mission files that names a script, with its document. <c>Rule</c> is the data
    /// list line of its rule, or null when no rule of the list <c>cutscene</c> reads the value.</summary>
    private sealed record IniLine(SectionRef Section, EditDocument Document, int Index, string Key, int KeyLine,
        int ValueIndex, ListReference? Rule);

    /// <summary>The INI lines of W outside the mission files that name a script, in scan order.</summary>
    private static IEnumerable<IniLine> IniLines(EditSession session, string script)
    {
        var rules = session.Lists.ReferencesTo(CutsceneList, ContentPaths.DataValue(script) ?? script);
        foreach (var line in session.CutsceneUsedBy(script).Where(r => !session.Missions.IsMissionFile(r.File)))
        {
            if (session.OpenDocument(line.File) is not { } document || line.SectionIndex >= document.Working.Count)
                continue;
            var section = new SectionRef(document.Path, document.IdentityAt(line.SectionIndex));
            var rule = rules.FirstOrDefault(r => r.Section == section && SameKey(r.Key, line.Key) &&
                                                 r.Line == line.KeyLine && r.Index == line.ValueIndex);
            yield return new IniLine(section, document, line.SectionIndex, line.Key, line.KeyLine, line.ValueIndex, rule);
        }
    }

    /// <summary>The mission lines of W that name a script in any spelling of its path, each with its document and the
    /// index of its section.</summary>
    private static IEnumerable<(MissionNameUse Use, EditDocument Document, int Index)> MissionUses(EditSession session,
        string script)
    {
        var references = session.Missions.References;
        var spellings = references.Names(MissionReferences.CutsceneKinds, BaseScenePlans.NamesFile(script));
        foreach (var use in references.Uses(MissionReferences.CutsceneKinds, spellings))
        {
            var document = session.OpenDocument(use.Script)!;
            yield return (use, document, document.IndexOf(use.Section.Id));
        }
    }

    /// <summary>
    /// Why a rename does not change a line that names a script, or null when it changes it. The editor cannot change
    /// the line, or the line comes from the lower layer. It comes from the lower layer when the lower section has more
    /// lines of the key with the script than W has before the line.
    /// </summary>
    /// <param name="index">The index of the section in W.</param>
    /// <param name="keyLine">The place of the line among the lines of its key in the section, from 0.</param>
    /// <param name="valueIndex">The place of the value in the line, from 0.</param>
    private static string? KeptReason(EditDocument document, int index, string key, int keyLine, int valueIndex,
        string script)
    {
        if (document.ReadOnlyReasonAt(index) is { } reason)
        {
            return $"The editor cannot change this line: {reason} The line keeps the old path, so the game does not " +
                   "find the cutscene of this line.";
        }
        if (document.BaseSection(document.IdentityAt(index)) is not { } lower)
            return null;
        var names = BaseScenePlans.NamesFile(script);
        bool Names(Entry entry) => SameKey(entry.Name, key) && valueIndex < entry.Count &&
                                   entry[valueIndex].ToString() is { } text && names(text.Trim());
        var before = document.Working[index].Where(e => SameKey(e.Name, key)).Take(keyLine).Count(Names);
        return before < lower.Count(Names) ? LowerLine : null;
    }

    /// <summary>Adds a line that keeps the old path of a renamed script: "Missing" for a line of a data list rule, else a
    /// warning.</summary>
    private static void Keep(IniLine line, string reason, List<MissingReference> missing, List<Diagnostic> warnings)
    {
        if (line.Rule is { } rule)
            missing.Add(new MissingReference(rule, reason, rule.Rule.Closed));
        else
            warnings.Add(Warning(line, reason));
    }

    /// <summary>Adds a line that names a deleted script. A line of a data list rule shows "Missing" with the consequence
    /// of its rule. Another line gets a warning.</summary>
    private static void Gone(IniLine line, List<MissingReference> missing, List<Diagnostic> warnings)
    {
        if (line.Rule is { } rule)
            missing.Add(new MissingReference(rule, rule.Rule.ConsequenceText, rule.Rule.Closed));
        else
            warnings.Add(Warning(line, "The line keeps the path of the deleted cutscene, so the game does not find it."));
    }

    private static Diagnostic Warning(IniLine line, string text) =>
        Diagnostic.Warning(line.Section.Path, $"{line.Section.Id}: the '{line.Key}' line names the cutscene. {text}")
            with { Target = line.Section, Key = line.Key };

    /// <summary>What a mission line that names a deleted script does in the game, by the key of the line.</summary>
    private static string GoneConsequence(string key)
    {
        if (MissionIndex.Is(key, "Act_CallThorn"))
            return "The game plays no cutscene for this line, because the file is gone.";
        return MissionIndex.Is(key, "Act_RemoveAmbient")
            ? "This line has no effect in the game, because the file is gone."
            : "The game plays no script for this line, because the file is gone.";
    }

    private static bool SameKey(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
