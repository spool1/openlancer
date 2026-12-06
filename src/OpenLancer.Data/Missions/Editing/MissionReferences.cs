using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Missions.Editing;

/// <summary>One value of a mission line that names a name of the game data outside the scripts.</summary>
/// <param name="Script">The install path of the script.</param>
/// <param name="Section">The section of the line.</param>
/// <param name="Row">The index of the line in its section.</param>
/// <param name="Value">The index of the value in the line.</param>
/// <param name="Key">The key of the line.</param>
/// <param name="Name">The name that the value names, as the line writes it, without the spaces at its ends.</param>
public sealed record MissionNameUse(string Script, SectionRef Section, int Row, int Value, string Key, string Name);

/// <summary>
/// The reference provider of the mission editor for the world edits (section 4.10 of the M6b design, decision D668).
/// The M3 rename of a system object or a base, and the Database rename of a good, an equipment item or a ship, ask it
/// for the mission lines that name the item. The rename then changes these lines through the mission editor, in the
/// same entry of the edit history. A delete leaves them "Missing" (rule M23).
/// </summary>
public sealed class MissionReferences
{
    private readonly EditSession session;

    internal MissionReferences(EditSession session)
    {
        this.session = session;
    }

    /// <summary>The kinds of the mission values that name a system object: the system objects, and the names of the
    /// label rule that are not items of the script.</summary>
    public static readonly IReadOnlyList<MissionValueKind> ObjectKinds = [MissionValueKind.SystemObject, MissionValueKind.Object];

    /// <summary>The kinds of the mission values that name a voice: the <c>voice</c> of an <c>[NPC]</c> and of an
    /// <c>[MsnSolar]</c>, and the voice values of <c>Act_SendComm</c> and <c>Act_EtherComm</c>.</summary>
    public static readonly IReadOnlyList<MissionValueKind> VoiceKinds = [MissionValueKind.Voice];

    /// <summary>The kinds of the mission values that name a comm line: the line values of <c>Act_SendComm</c>,
    /// <c>Act_EtherComm</c> and <c>Cnd_CommComplete</c>, and the line of a <c>[Dialog]</c>. A comm line name is a name
    /// in one voice, so give these kinds with the filter of <see cref="OfVoice"/>.</summary>
    public static readonly IReadOnlyList<MissionValueKind> CommLineKinds = [MissionValueKind.CommLine];

    /// <summary>The kinds of the mission values that name a sound: the sound of <c>Act_PlaySoundEffect</c> and the
    /// tracks of <c>Act_PlayMusic</c>.</summary>
    public static readonly IReadOnlyList<MissionValueKind> SoundKinds = [MissionValueKind.Sound];

    /// <summary>The kinds of the mission values that name a base scene file: the file of <c>Act_AddRTC</c>,
    /// <c>Act_RemoveRTC</c> and <c>Cnd_RTCDone</c>.</summary>
    public static readonly IReadOnlyList<MissionValueKind> BaseSceneKinds = [MissionValueKind.BaseScene];

    /// <summary>The kinds of the mission values that name a cutscene script: the file of <c>Act_CallThorn</c>,
    /// <c>Act_AddAmbient</c> and <c>Act_RemoveAmbient</c>.</summary>
    public static readonly IReadOnlyList<MissionValueKind> CutsceneKinds =
        [MissionValueKind.SpaceCutscene, MissionValueKind.AmbientScript];

    /// <summary>The values of the lines of the mission scripts that name a name of some kinds, without letter case. A
    /// name of the label rule counts only when the script has no ship, formation, solar, loot or label with the
    /// name.</summary>
    /// <param name="filter">Gets the script and each line with such a value, and gives false for a line that does not
    /// count, or null when each line counts. An example is <see cref="OfVoice"/>.</param>
    public IReadOnlyList<MissionNameUse> Uses(IReadOnlyCollection<MissionValueKind> kinds, string name,
        Func<MissionDocument, MissionLine, bool>? filter = null) =>
        Uses(kinds, [name], filter);

    /// <summary>The values of the lines of the mission scripts that name one of some names of some kinds, as
    /// <see cref="Uses(IReadOnlyCollection{MissionValueKind}, string, Func{MissionDocument, MissionLine, bool})"/>
    /// finds them for one name. One read of the scripts finds all names, so use it for many names. Each use gives its
    /// name in <see cref="MissionNameUse.Name"/>.</summary>
    public IReadOnlyList<MissionNameUse> Uses(IReadOnlyCollection<MissionValueKind> kinds, IEnumerable<string> names,
        Func<MissionDocument, MissionLine, bool>? filter = null)
    {
        var set = MissionLinks.NameSet(names);
        var result = new List<MissionNameUse>();
        if (set.Count == 0)
            return result;
        foreach (var document in Scripts())
        {
            MissionDocument? script = null;
            foreach (var (section, row, value) in MissionLinks.Naming(MissionSchema.Retail, document.Working, kinds, set))
            {
                var name = MissionIndex.Text(document.Working[section][row][value]);
                if (kinds.Contains(MissionValueKind.Object) && !kinds.Contains(MissionValueKind.Ship) &&
                    NamesScriptItem(document, name))
                    continue;
                if (filter != null)
                {
                    script ??= MissionDocument.Of(document.Path, document.Working, document.IsBinary);
                    var at = script.Sections[section];
                    var spec = MissionIndex.Is(at.Type, "NPCShipArch")
                        ? MissionSchema.Retail.ShipBuild
                        : MissionSchema.Retail.Section(at.Type);
                    if (!filter(script, MissionLine.Of(at, row, MissionSchema.Retail, spec)))
                        continue;
                }
                result.Add(new MissionNameUse(document.Path, new SectionRef(document.Path, document.IdentityAt(section)), row,
                    value, document.Working[section][row].Name, name));
            }
        }
        return result;
    }

    /// <summary>
    /// The texts of the values of some kinds in the mission files that pass a test, each one time, in the order of the
    /// files. An example is each spelling of the path of one base scene file, for <see cref="Rename"/> and
    /// <see cref="Missing"/>.
    /// </summary>
    /// <param name="matches">Gets the text of a value without the spaces at its ends, and gives true for a value that
    /// counts.</param>
    /// <param name="same">The compare of two texts that count as one, or null to compare them without letter
    /// case.</param>
    internal IReadOnlyList<string> Names(IReadOnlyCollection<MissionValueKind> kinds, Func<string, bool> matches,
        StringComparer? same = null)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(same ?? StringComparer.OrdinalIgnoreCase);
        foreach (var document in Scripts())
        {
            foreach (var (section, row, value) in MissionLinks.Naming(MissionSchema.Retail, document.Working, kinds, matches))
            {
                var name = MissionIndex.Text(document.Working[section][row][value]);
                if (seen.Add(name))
                    result.Add(name);
            }
        }
        return result;
    }

    /// <summary>
    /// The session command that gives the mission lines of a name its new name, or null when no line names it. A line of
    /// a section that the editor cannot change stays, and a warning tells it.
    /// </summary>
    /// <param name="changed">Gets each section of a mission script whose lines the command changes, once, for example a
    /// trigger. Null drops them.</param>
    /// <param name="filter">Gives false for a line that keeps the old name, as in <see cref="Uses"/>.</param>
    internal EditCommand? Rename(IReadOnlyCollection<MissionValueKind> kinds, string oldName, string newName,
        List<Diagnostic> warnings, List<SectionRef>? changed = null, Func<MissionDocument, MissionLine, bool>? filter = null)
    {
        var commands = new List<MissionCommand>();
        foreach (var use in Uses(kinds, oldName, filter))
        {
            var document = session.OpenDocument(use.Script)!;
            var index = document.IndexOf(use.Section.Id);
            if ((session.ReadOnlyReason ?? document.ReadOnlyReasonAt(index)) is { } reason)
            {
                warnings.Add(Diagnostic.Warning(use.Script,
                    $"{use.Section.Id}: the editor cannot change the '{use.Key}' line: {reason} The line names the old " +
                    "name, and the save stops until you fix it.") with { Target = use.Section, Key = use.Key });
                continue;
            }
            commands.Add(new SetLineValue(new RowRef(new ItemRef(use.Script, use.Section.Id), use.Row) { ExpectKey = use.Key },
                MissionValue.Of(newName)) { Index = use.Value });
            if (changed != null && !changed.Contains(use.Section))
                changed.Add(use.Section);
        }
        return commands.Count == 0
            ? null
            : new MissionPlanCommand($"Rename {oldName} to {newName} in the missions", session.Missions, commands);
    }

    /// <summary>The mission lines that show "Missing" after a delete of names (decision D81). The save stops at each of
    /// them until a fix (rule M23).</summary>
    /// <param name="filter">Gives false for a line that does not name a deleted item, as in <see cref="Uses"/>. An
    /// example is <see cref="OfVoice"/> for the comm lines of one voice.</param>
    public IReadOnlyList<ResultMissing> Missing(IReadOnlyCollection<MissionValueKind> kinds, IEnumerable<string> names,
        Func<MissionDocument, MissionLine, bool>? filter = null) =>
        names.SelectMany(name => Uses(kinds, name, filter)).Select(use => new ResultMissing(
                ItemRefs.Canonical(session, use.Section), use.Key,
                "The game ignores this line, because the game data has no item with this name.", true))
            .ToList();

    /// <summary>
    /// The filter of the mission lines whose comm line value names a line of a voice (see
    /// <see cref="VoiceIndex.NamesLineOf"/>). A line that sends a comm line counts when it sends it with the voice. A line
    /// that waits for a comm line counts when its script sends the line with the voice. The filter reads the voices of W
    /// when it runs.
    /// </summary>
    internal Func<MissionDocument, MissionLine, bool> OfVoice(string voice) =>
        (script, line) => session.Voices.NamesLineOf(script, line, voice);

    /// <summary>The mission files of the session: the mission scripts of W and their ship build files.</summary>
    private IEnumerable<EditDocument> Scripts() =>
        session.Missions.ScriptPaths().Concat(session.ShipBuildFilesOfScripts()).Distinct(VfsPath.Comparer)
            .Select(session.OpenDocument).OfType<EditDocument>().Where(d => d.State.Exists);

    /// <summary>True when a script has a ship, a formation, a solar, a loot or a label with a name.</summary>
    private static bool NamesScriptItem(EditDocument document, string name)
    {
        foreach (var section in document.Working)
        {
            var kind = MissionSection.KindOf(section.Name);
            if (kind is not (MissionSectionKind.Ship or MissionSectionKind.Formation or MissionSectionKind.Solar or
                MissionSectionKind.Loot or MissionSectionKind.RandomEncounter))
                continue;
            if (kind != MissionSectionKind.RandomEncounter &&
                string.Equals(SectionIdentity.KeyOf(section)?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
            if (section.Any(e => MissionIndex.Is(e.Name, "label") && e.Count > 0 && MissionIndex.Is(MissionIndex.Text(e[0]), name)))
                return true;
        }
        return false;
    }
}
