using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using LibreLancer;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using OpenLancer.Data.Audio;
using OpenLancer.Data.Editing.Assets;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    private MissionEditor? missions;

    /// <summary>
    /// The mission editor of the session: the only write path for mission files (section 4 of the M6b design, decision
    /// D660). The studio, the M3 rename and delete, the headless host and the agent tools use this instance.
    /// </summary>
    public MissionEditor Missions => missions ??= new MissionEditor(this, new SessionMissionWorld(this));

    // The scripts and the files of the NPC ship builds of the last run of the mission checks, or null before the first
    // run. The roles 'mission' and 'mission_ships' read them.
    private IReadOnlyList<string>? missionScripts;
    private IReadOnlyList<string>? missionShipFiles;
    private int missionGeneration;

    // The links of the mission lists, with the edit view, the sections of freelancer.ini and the link revision of the
    // read. The read writes each link to the engine log, so the session reads the lists again only when one of them
    // changes, not at each run.
    private (ModOverlay View, IReadOnlyList<Section> Ini, long Revision, MissionListLinks Links)? missionLinks;

    /// <summary>The mission scripts of the edit view for the role <c>mission</c>: the scripts of the last run of the
    /// mission checks, or the slot scripts before the first run (section 14.1 of the M6a design).</summary>
    internal IReadOnlyList<string> MissionScriptPaths => missionScripts ??= SlotScriptPaths();

    /// <summary>The files of the NPC ship builds for the role <c>mission_ships</c>: the files of the last run, or the
    /// files of the folder rules before the first run, and the ship build file that each script of W names. So a new
    /// ship build file of a script gives its names before the next run, also in a session without a worker, for example
    /// of an agent host.</summary>
    internal IReadOnlyList<string> MissionShipPaths =>
        (missionShipFiles ??= NpcShipFiles.Find(relative => DataPaths.Resolve(FreelancerIni, relative), EditViewFolders, []))
        .Concat(ShipBuildFilesOfScripts()).Distinct(VfsPath.Comparer).ToList();

    /// <summary>
    /// Makes the snapshot of a run of the mission checks (section 12.3 of the M6a design). Call it on the UI thread: it
    /// reads the data lists. The run gets a new generation, so the result of an older run is dropped. The snapshot has
    /// the overlay of W of the mission files that the session changed and did not save (section 7 of the M6b design).
    /// </summary>
    /// <param name="coverage">The OpenLancer marks of the engine.</param>
    public MissionInputs MissionInputs(IEngineCoverage coverage) =>
        (MissionWorldInputs(coverage) with { Generation = ++missionGeneration }).WithOverlay(MissionOverlay());

    /// <summary>The snapshot of the names of the game data for the mission checks, with the voice data of W and the
    /// facts of the cutscenes that the mission lines play in space (see <see cref="MissionCutsceneFacts"/>), without an
    /// overlay and without a new generation. The mission editor keeps it until the names or the facts change.</summary>
    internal MissionInputs MissionWorldInputs(IEngineCoverage coverage)
    {
        // The facts need the scan of the cutscene lines. It runs while the names of the game data load.
        StartEditViewScan();
        var files = EditView.CreateFileSystem();
        var baseFiles = EditView.Base.OpenFileSystem();
        var names = WorldLists.ToDictionary(l => l.Kind, l => (IEnumerable<string>)ListNames(l.List));
        names[MissionValueKind.SystemObject] = Nicknames.All.Where(n => !n.IsZone).Select(n => n.Name).ToList();
        var ini = FreelancerIni;
        var objects = SystemObjects(out var objectVoices);
        // The voice rules read the voice data of W from the world, so the worker does not read the session.
        var facts = Voices.Facts(objectVoices);
        // W decides for a new cutscene: a line can name it before its save, and the undo of New cutscene removes it.
        var cutsceneFiles = NewCutsceneDocuments.ToDictionary(d => d.Path, d => d.State.Exists, VfsPath.Comparer);
        var world = new MissionWorld(names, relative =>
                    DataPaths.Resolve(ini, relative) is { } path &&
                    (cutsceneFiles.TryGetValue(path, out var exists) ? exists : files.FileExists(path)),
                BaseSystems(), objects)
            .WithVoices(facts)
            .WithCutscenes(MissionCutsceneFacts);
        var modOf = FileMods();
        var removed = RemovedNames(baseFiles, world, modOf);
        var baseWorld = removed.Count > 0 ? world.WithRemoved(removed) : null;
        if (BaseVoiceFacts(baseFiles, facts, modOf) is { } baseVoices)
            baseWorld = (baseWorld ?? world).WithVoices(baseVoices);
        var targets = ActiveMod?.Manifest.Targets;
        return new MissionInputs
        {
            EditView = files,
            BaseView = baseFiles,
            FreelancerIni = ini,
            World = world,
            BaseWorld = baseWorld,
            Ledger = new LedgerView(EditView.Ledger),
            Coverage = coverage,
            ActiveModId = ActiveMod?.Id,
            Links = MissionLinksOf(files, ini),
            Options = new MissionCheckOptions(targets?.Contains(ModTargets.OpenLancer) == true),
            Generation = missionGeneration,
        };
    }

    /// <summary>
    /// The links of the mission lists of W: W of each list that the session changed and did not save, and the other
    /// lists of the edit view. A link to a new script of W has its script, and a link to a script that W deletes has
    /// none. The session reads the lists again only when the edit view, <c>freelancer.ini</c> or
    /// <see cref="LinkRevision"/> changes. Call it on the UI thread, because the read writes to the engine log.
    /// </summary>
    /// <param name="files">A file system of the edit view.</param>
    /// <param name="ini">The sections of <c>freelancer.ini</c>.</param>
    private MissionListLinks MissionLinksOf(FileSystem files, IReadOnlyList<Section> ini)
    {
        if (missionLinks is var (view, readIni, revision, read) && ReferenceEquals(view, EditView) &&
            ReferenceEquals(readIni, ini) && revision == LinkRevision)
            return read;
        var links = MissionListLinks.Read(new FileSystem(new WorkingFiles(this, files)), ini);
        missionLinks = (EditView, ini, LinkRevision, links);
        return links;
    }

    /// <summary>
    /// The mission lists of W now: the sections of each list in the order of the engine reader. Unlike the links of
    /// <see cref="MissionInputs"/>, the read also sees the changes of an open batch, and it does not run the engine
    /// reader, so it writes nothing to the engine log. The commands of the links use it.
    /// </summary>
    internal IReadOnlyList<MissionListFile> WorkingMissionLists() =>
        MissionListLinks.ReadLists(new FileSystem(new WorkingFiles(this, EditView.CreateFileSystem())), FreelancerIni);

    /// <summary>The install path of the mission list of a mod, <c>DATA\MODS\&lt;mod id&gt;\ol_missions.ini</c>, or null
    /// when <c>freelancer.ini</c> has no data path.</summary>
    /// <param name="modId">The id of the mod: the name of its folder below <c>DATA\MODS</c>.</param>
    internal string? MissionListPath(string modId) =>
        DataPath($@"MODS\{modId}\{LibreLancer.Data.Schema.MissionLists.MissionList.FileName}");

    /// <summary>The story slot whose script is at an install path, or null.</summary>
    /// <param name="path">An install path in normal form.</param>
    internal StorySlot? StorySlotOf(string path) =>
        MissionSchema.Retail.StorySlots.FirstOrDefault(s =>
            MissionFiles.SlotPath(FreelancerIni, s) is { } slot && VfsPath.Comparer.Equals(slot, path));

    /// <summary>
    /// The files of the edit view with W of each INI file that the session changed and did not save: a file that W
    /// deletes does not exist, and a new file of W exists. The provider reads W when the file system asks, so use it only
    /// on the UI thread, for one read.
    /// </summary>
    private sealed class WorkingFiles(EditSession session, FileSystem view) : IFileProvider
    {
        // The bytes of W of each changed file that the read opened, so a second open does not write the text again.
        private readonly Dictionary<string, byte[]?> working = new(VfsPath.Comparer);

        public Stream? Open(string filename)
        {
            if (Changed(filename) is not { } document)
                return view.FileExists(filename) ? view.Open(filename) : null;
            if (!working.TryGetValue(document.Path, out var bytes))
                working[document.Path] = bytes = document.WorkingBytes();
            return bytes == null ? null : new MemoryStream(bytes, false);
        }

        public bool FileExists(string filename) =>
            VfsPath.Normalize(filename) is { } normal && session.HasFile(normal);

        public bool GetBackingFileName(string path, out string? fileName)
        {
            // The file on disk does not hold W of a changed file.
            fileName = Changed(path) == null ? view.GetBackingFileName(path) : null;
            return fileName != null;
        }

        public IEnumerable<string> GetFiles(string path)
        {
            var names = new HashSet<string>(view.GetFiles(path), VfsPath.Comparer);
            foreach (var document in ChangedDocuments())
            {
                if (!VfsPath.Comparer.Equals(VfsPath.Parent(document.Path), VfsPath.Normalize(path)))
                    continue;
                var name = document.Path[(document.Path.LastIndexOf('\\') + 1)..];
                if (document.State.Exists)
                    names.Add(name);
                else
                    names.Remove(name);
            }
            return names;
        }

        public IEnumerable<string> GetDirectories(string path)
        {
            var names = new HashSet<string>(view.GetDirectories(path), VfsPath.Comparer);
            if (VfsPath.Normalize(path) is not { } folder)
                return names;
            foreach (var document in ChangedDocuments().Where(d => d.State.Exists))
            {
                // The folder directly below the asked folder that holds the new file, if any.
                for (var parent = VfsPath.Parent(document.Path); parent.Length > 0; parent = VfsPath.Parent(parent))
                {
                    if (!VfsPath.Comparer.Equals(VfsPath.Parent(parent), folder))
                        continue;
                    names.Add(parent[(parent.LastIndexOf('\\') + 1)..]);
                    break;
                }
            }
            return names;
        }

        public void Refresh()
        {
            // W changes only through the commands of the session.
        }

        private EditDocument? Changed(string path) =>
            VfsPath.Normalize(path) is { } normal && session.documents.TryGetValue(normal, out var document) &&
            !ReferenceEquals(document.State, document.Initial)
                ? document
                : null;

        private IEnumerable<EditDocument> ChangedDocuments() =>
            session.documents.Values.Where(d => !ReferenceEquals(d.State, d.Initial));
    }

    /// <summary>The message of the guard of the mission files (decision D660).</summary>
    internal static string MissionGuardMessage(string path) =>
        $"{path} is a mission file. Change it with the mission commands, so that the checks, the references and the " +
        "undo of the missions follow the edit.";

    /// <summary>
    /// True when the guard of the mission files covers a file (section 4.1 of the M6b design, decision D660): a mission
    /// script, and each ship build file that a <c>[Mission] npc_ship_file</c> line of a script names. The shared files
    /// directly in <c>DATA\MISSIONS</c>, for example <c>npcships.ini</c> and the pilot files, and the encounter files
    /// are world data (review finding RB2, final finding 5 of MCP1-3). A file with a section that is not a ship build
    /// is world data too, also when a script names it, for example after a change outside the editor.
    /// </summary>
    /// <param name="path">An install path in normal form.</param>
    internal bool IsGuardedMissionFile(string path)
    {
        if (!SectionKeys.IsMissionFile(path))
            return false;
        if (OpenDocument(path) is { HoldsScript: true })
            return true;
        if (!MissionFiles.CanBeOwnShipFile(path, DataPath("MISSIONS")) || !HoldsOnlyShipBuilds(path))
            return false;
        return ShipBuildFilesOfScripts().Contains(path);
    }

    /// <summary>True when W of a file has only <c>[NPCShipArch]</c> sections and the file is not a script, or when the
    /// file does not exist. Only such a file can be the ship build file of a script (user decision of 2026-11-01, item
    /// 20 of the accepted differences of MCP1-3).</summary>
    /// <param name="path">An install path in normal form.</param>
    internal bool HoldsOnlyShipBuilds(string path) =>
        OpenDocument(path) is not { State.Exists: true } document || !document.HoldsScript && OnlyShipBuilds(document.Working);

    /// <summary>True for a file that the <c>npc_ship_file</c> line of a script can name: a file below
    /// <c>DATA\MISSIONS</c> outside the encounters folder that <see cref="HoldsOnlyShipBuilds"/> takes (final finding 5
    /// of MCP1-3). This includes a shared file directly in <c>DATA\MISSIONS</c>, for example <c>npcships.ini</c>, and a
    /// path without a file.</summary>
    /// <param name="path">An install path in normal form.</param>
    internal bool CanBeShipBuildFile(string path) =>
        (DataPath("MISSIONS") is not { } missions || MissionFiles.IsScanned(path, missions)) && HoldsOnlyShipBuilds(path);

    /// <summary>True when each section is an <c>[NPCShipArch]</c> section.</summary>
    internal static bool OnlyShipBuilds(IEnumerable<Section> sections) =>
        sections.All(s => s.Name.Equals("NPCShipArch", StringComparison.OrdinalIgnoreCase));

    private (int Revision, HashSet<string> Files)? shipBuildFiles;

    /// <summary>The ship build files that the <c>[Mission] npc_ship_file</c> lines of the scripts of W name (see
    /// <see cref="MissionEditor.ScriptPaths"/>). The session makes the set again after a growth of
    /// <see cref="CacheRevision"/> and after each change of a file under <c>DATA\MISSIONS</c> (see
    /// <see cref="ForgetShipBuildFiles"/>).</summary>
    internal IReadOnlySet<string> ShipBuildFilesOfScripts()
    {
        if (shipBuildFiles is var (revision, known) && revision == CacheRevision)
            return known;
        var files = new HashSet<string>(VfsPath.Comparer);
        var scripts = Missions.ScriptPaths();
        foreach (var script in scripts)
        {
            if (ShipBuildFileOf(script) is { } file)
                files.Add(file);
        }
        shipBuildFiles = (CacheRevision, files);
        return files;
    }

    /// <summary>
    /// Forgets the ship build files of the scripts when a command changes a file under <c>DATA\MISSIONS</c>, or a file
    /// that the scope does not name. A mission plan command makes all the changes of a batch before
    /// <see cref="CacheRevision"/> grows, and each command of the batch reads the guard of the mission files. So the
    /// guard reads W after each change: a file that an earlier command of the batch stops naming is world data for the
    /// later commands, also when a command before that read the guard (final finding of MCP1-3).
    /// </summary>
    /// <param name="path">The install path of the changed file, or null when the scope does not name the file.</param>
    private void ForgetShipBuildFiles(string? path)
    {
        if (path == null || SectionKeys.IsMissionFile(path))
            shipBuildFiles = null;
    }

    /// <summary>The install path of the ship build file that the <c>[Mission] npc_ship_file</c> line of W of a script
    /// names, or null.</summary>
    internal string? ShipBuildFileOf(string script) =>
        OpenDocument(script) is { } document ? ShipBuildFileOf(document.Working) : null;

    /// <summary>The install path of the ship build file that the <c>[Mission] npc_ship_file</c> line of the sections of
    /// a script names, or null.</summary>
    internal string? ShipBuildFileOf(IReadOnlyList<Section> sections) =>
        sections.FirstOrDefault(s => s.Name.Equals("Mission", StringComparison.OrdinalIgnoreCase)) is { } mission &&
        ItemIndex.First(mission, "npc_ship_file") is { } relative && MissionFiles.RelativeOf(relative) is { } normal
            ? DataPath(normal)
            : null;

    /// <summary>
    /// The document of a new whole file of the active mod at an install path (decision D680). The document exists
    /// in the session, but the file exists only after a command makes it. A path that the session has a document for
    /// gives that document.
    /// </summary>
    /// <exception cref="ArgumentException">The path is not an install path.</exception>
    internal EditDocument NewWholeDocument(string path)
    {
        var normal = Data.Editing.Commands.InstallPaths.TryParse(path) ??
                     throw new ArgumentException($"{path} is not an install path.", nameof(path));
        if (TryDocument(normal, out var known))
            return known!;
        normal = LetterCaseOfFiles(normal);
        var document = EditDocument.NewWhole(normal);
        documents[normal] = document;
        return document;
    }

    /// <summary>True when the lower layer has a file at an install path: the base data or a lower mod. A whole file of
    /// the active mod at that path takes its place.</summary>
    /// <param name="path">An install path in normal form.</param>
    internal bool LowerLayerHas(string path) =>
        lowerView.MergedDocument(path) != null || lowerView.CreateFileSystem().FileExists(path);

    /// <summary>The install paths of the mission scripts that the session opened and that exist in W.</summary>
    internal IEnumerable<string> OpenMissionScripts() =>
        documents.Values.Where(d => d is { HoldsScript: true, State.Exists: true }).Select(d => d.Path);

    /// <summary>The install paths of the files that the session opened and that exist in W, except the scripts. So the
    /// list of the field "Ship build file" keeps a new ship build file that no line names now (#18).</summary>
    internal IReadOnlyList<string> OpenFilesExceptScripts() =>
        documents.Values.Where(d => d is { HoldsScript: false, State.Exists: true }).Select(d => d.Path).ToList();

    /// <summary>A new number for a run of the mission checks, so the result of an older run is dropped.</summary>
    internal int NextMissionGeneration() => ++missionGeneration;

    /// <summary>
    /// W of the files under <c>DATA\MISSIONS</c> that the session changed and did not save (section 7 of the M6b
    /// design). A run of the mission checks reads them in place of the files of the edit view.
    /// </summary>
    /// <param name="withSlots">False to leave out the scripts of the story slots. The link checks do not read their
    /// state, and the compare of a large changed script takes time at each command.</param>
    internal IReadOnlyDictionary<string, MissionOverlayFile> MissionOverlay(bool withSlots = true)
    {
        var result = new Dictionary<string, MissionOverlayFile>(VfsPath.Comparer);
        foreach (var (path, document) in documents)
        {
            if (!ReferenceEquals(document.State, document.Initial) && SectionKeys.IsMissionFile(path) &&
                (withSlots || StorySlotOf(path) == null))
                result[path] = OverlayOf(document, document.State);
        }
        return result;
    }

    /// <summary>
    /// W of a state of a mission file for the overlay of a run, with the mods that change the file and each section: the
    /// lower mods that the lower layer records, and the active mod for each section that W changes. So a problem of an
    /// unsaved edit has the origin of the active mod (decision D551).
    /// </summary>
    internal MissionOverlayFile OverlayOf(EditDocument document, DocumentState state)
    {
        var path = document.Path;
        var active = ActiveMod?.Id;
        var ledger = lowerView.Ledger;
        var sections = new Dictionary<SectionIdentity, IReadOnlyList<string>>();
        foreach (var (id, baseId, changed) in document.Compare(state))
        {
            IReadOnlyList<string> mods = baseId != null && !document.IsWholeFile ? ledger.ModsThatChangeSection(path, baseId) : [];
            if (changed && active != null)
                mods = [.. mods.Where(m => m != active), active];
            if (mods.Count > 0)
                sections[id] = mods;
        }
        IReadOnlyList<string> fileMods = document.IsWholeFile ? [] : ledger.ModsThatChangeFile(path);
        if (active != null && document.ChangesBase(state))
            fileMods = [.. fileMods.Where(m => m != active), active];
        return new MissionOverlayFile(state.Working, document.IsBinary)
        {
            Exists = state.Exists,
            FileMods = fileMods,
            ReplacedBy = document.IsWholeFile ? active : ledger.ReplacedBy(path),
            SectionMods = sections,
            State = state,
        };
    }

    /// <summary>The kinds of the checks whose names come from a data list of the edit view, with the id of the
    /// list.</summary>
    private static readonly (MissionValueKind Kind, string List)[] WorldLists =
    [
        (MissionValueKind.System, "system"), (MissionValueKind.Base, "base"), (MissionValueKind.Faction, "faction"),
        (MissionValueKind.ShipArch, "ship"), (MissionValueKind.Loadout, "loadout"), (MissionValueKind.Pilot, "pilot"),
        (MissionValueKind.Voice, "voice"), (MissionValueKind.Good, "good"), (MissionValueKind.Equipment, "equipment"),
        (MissionValueKind.Head, "head"), (MissionValueKind.Body, "body"), (MissionValueKind.Accessory, "accessory"),
        (MissionValueKind.NpcShipArch, "npc_ship_arch"), (MissionValueKind.FormationShape, "formation_shape"),
        (MissionValueKind.CommLine, "comm_line"), (MissionValueKind.Fuse, "fuse"),
    ];

    /// <summary>The kind of the mission values whose names come from a data list, or null.</summary>
    internal static MissionValueKind? MissionKindOfList(string list) =>
        WorldLists.Where(l => l.List.Equals(list, StringComparison.OrdinalIgnoreCase)).Select(l => (MissionValueKind?)l.Kind)
            .FirstOrDefault();

    /// <summary>
    /// Gives the last mod that changes a file, or null when no mod changes it (decision D551 of the M6a design). A file
    /// that the active mod changes, also with an edit that it did not save, has the active mod as its last mod (section
    /// 6.10 of the M6b design).
    /// </summary>
    private Func<string, string?> FileMods()
    {
        var ledger = EditView.Ledger;
        var active = ActiveChangedPaths().ToHashSet(VfsPath.Comparer);
        return path =>
        {
            var normal = VfsPath.Normalize(path) ?? path;
            if (active.Contains(normal))
                return ActiveMod!.Id;
            return ledger.ModsThatChangeFile(normal) is [.., var last] ? last : null;
        };
    }

    /// <summary>
    /// The names that the base folder without mods (B) has and the edit view does not have, by kind, each with the last
    /// mod that changes its file (decision D551 of the M6a design). A mod removes or renames such a name, so a mission
    /// line that names it has a problem only with the mods. Only the files that the mods change can lose a name, so a
    /// profile without mods reads no file.
    /// </summary>
    /// <param name="modOf">Gives the last mod that changes a file (see <see cref="FileMods"/>).</param>
    private Dictionary<MissionValueKind, IReadOnlyDictionary<string, string>> RemovedNames(FileSystem baseFiles,
        MissionWorld world, Func<string, string?> modOf)
    {
        var result = new Dictionary<MissionValueKind, IReadOnlyDictionary<string, string>>();
        if (EditView.Mods.Count == 0)
            return result;
        foreach (var (kind, list) in WorldLists)
        {
            if (Lists.NamesOnlyInBase(list, baseFiles, modOf) is { Count: > 0 } only)
                result[kind] = only;
        }
        // The objects of the system files, as the nickname index reads them: the [Object] sections.
        var objects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Systems.Files)
        {
            if (modOf(path) is not { } mod || DataLists.BaseSections(baseFiles, path) is not { } sections)
                continue;
            foreach (var section in sections.Where(s => s.Name.Equals("Object", StringComparison.OrdinalIgnoreCase)))
            {
                if (ItemIndex.First(section, "nickname") is { } nickname &&
                    !world.Has(MissionValueKind.SystemObject, nickname))
                    objects.TryAdd(nickname.Trim(), mod);
            }
        }
        if (objects.Count > 0)
            result[MissionValueKind.SystemObject] = objects;
        return result;
    }

    /// <summary>The install path of a path relative to the data folder of the edit view, or null.</summary>
    public string? DataPath(string relative) => DataPaths.Resolve(FreelancerIni, relative);

    /// <summary>The nickname of the system whose file has an object or a zone of a nickname. It is null when no system
    /// file has it (section 7.3 of the M6a design). The cross-links of the Mission tab use it for an item in another
    /// system.</summary>
    public string? SystemOfObject(string nickname) =>
        Nicknames.Taken(nickname) is { } name ? Systems.NicknameOf(name.Section.Path) : null;

    /// <summary>True when the active mod has a <c>targets</c> list without OpenLancer. The editor then hides the
    /// OpenLancer marks (AGENTS.md UI rule 4).</summary>
    public bool HidesOpenLancer => ActiveMod?.Manifest.Targets is { } targets && !targets.Contains(ModTargets.OpenLancer);

    /// <summary>Takes the result of a run of the mission checks: its scripts and files of NPC ship builds feed the
    /// roles. Returns false and takes nothing when a newer run started after the run of the result.</summary>
    public bool TakeMissionRun(MissionRunResult result)
    {
        if (result.Generation != missionGeneration)
            return false;
        missionScripts = result.Scripts.Where(s => s.State != MissionScriptState.Missing).Select(s => s.Path).ToList();
        missionShipFiles = result.ShipFiles;
        return true;
    }

    /// <summary>The install paths of the slot scripts that the edit view has.</summary>
    private IReadOnlyList<string> SlotScriptPaths()
    {
        var files = EditView.CreateFileSystem();
        return MissionSchema.Retail.StorySlots.Select(s => MissionFiles.SlotPath(FreelancerIni, s))
            .OfType<string>().Where(files.FileExists).ToList();
    }

    private IReadOnlyList<string> EditViewFolders(string path) => EditView.CreateFileSystem().GetDirectories(path);

    /// <summary>The values of a list of the edit view, or none when the list does not exist.</summary>
    private List<string> ListNames(string id) => Lists.List(id)?.Entries.Select(e => e.Value).ToList() ?? [];

    /// <summary>The system of a <c>[Base]</c> section of <c>universe.ini</c>: its <c>system</c> key, or null.</summary>
    internal string? SystemOfBase(SectionRef section) => Get(section) is { } view ? SceneSections.Last(view, "system") : null;

    /// <summary>The system of each base of the list of the bases. The suggested start place of a mission play reads the
    /// system of the base that the player launched from. The space facts of W read it too.</summary>
    internal Dictionary<string, string> BaseSystems()
    {
        var systems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Lists.List("base")?.Entries ?? [])
        {
            if (entry.Section is { } section && SystemOfBase(section) is { } system)
                systems.TryAdd(entry.Value, system);
        }
        return systems;
    }

    /// <summary>The objects of the system files of W, in file order, with their system, point, heading, jump and dock. The
    /// suggested start place of a mission play reads the point near an object and the jump gate or hole of a jump. The
    /// setup of a mission play puts the companions of the player in front of the dock object of a base.</summary>
    /// <param name="voices">The voice of each object, also of an object without a point, by its nickname without letter
    /// case. The first object of a nickname counts, as the game finds a speaker.</param>
    private List<WorldObject> SystemObjects(out Dictionary<string, string?> voices)
    {
        var objects = new List<WorldObject>();
        voices = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var obj in WorkingObjects())
        {
            voices.TryAdd(obj.Name, SpeakerVoices.ObjectVoice(obj.View));
            if (obj.System is not { } system || obj.Point is not { } point)
                continue;
            objects.Add(new WorldObject(obj.Name, system, point, obj.Rotation, SceneSections.Last(obj.View, "goto"))
            {
                DockWith = SceneSections.Last(obj.View, "dock_with"),
            });
        }
        return objects;
    }

    /// <summary>
    /// The objects of the nickname index of W, in its order, without the zones, each with its section in W and the pose
    /// that the engine reads from the section. A new system file of W counts. The mission play and the space facts of W
    /// (<see cref="Thn.SpaceFacts.From(EditSession)"/>) read them.
    /// </summary>
    internal IEnumerable<WorkingObject> WorkingObjects()
    {
        var systemOfFile = new Dictionary<string, string?>(VfsPath.Comparer);
        foreach (var name in Nicknames.All.Where(n => !n.IsZone))
        {
            if (Get(name.Section) is not { } view)
                continue;
            var path = name.Section.Path;
            if (!systemOfFile.TryGetValue(path, out var system))
                systemOfFile[path] = system = Systems.NicknameOf(path);
            var (point, rotation) = ObjectPose(view);
            yield return new WorkingObject(name.Name, view, system, point, rotation);
        }
    }

    /// <summary>
    /// The pose that the engine reads from the section of a system object: the last <c>pos</c> line, and the last
    /// <c>rotate</c> line as a rotation, as the engine makes it with
    /// <see cref="MathHelper.MatrixFromEulerDegrees(Vector3)"/>. The objects of W and the point forms of the agent tools
    /// (<see cref="PointRefs"/>) read the pose with this rule.
    /// </summary>
    /// <returns>The point, or null when the section has no <c>pos</c> line of three numbers, and the rotation, or the
    /// identity without a <c>rotate</c> line.</returns>
    internal static (Vector3? Point, Quaternion Rotation) ObjectPose(SectionView view)
    {
        Vector3? point = view.Lines("pos").LastOrDefault() is { } pos && PropGroupFile.TryPosition(pos.Values, out var at)
            ? at
            : null;
        var rotation = view.Lines("rotate").LastOrDefault() is { } rotate &&
                       PropGroupFile.TryPosition(rotate.Values, out var degrees)
            ? MathHelper.MatrixFromEulerDegrees(degrees).ExtractRotation()
            : Quaternion.Identity;
        return (point, rotation);
    }

    /// <summary>An object of W, with the pose that the engine reads from its section.</summary>
    /// <param name="Name">The nickname, as the section spells it.</param>
    /// <param name="System">The nickname of the system whose file has the object, as <c>universe.ini</c> spells it, or
    /// null when no <c>[system]</c> of W names the file.</param>
    /// <param name="Point">The last <c>pos</c> line, or null when the section has none or the line is not three
    /// numbers.</param>
    /// <param name="Rotation">The last <c>rotate</c> line as a rotation, as the engine makes it with
    /// <see cref="MathHelper.MatrixFromEulerDegrees(Vector3)"/>. The identity without the line.</param>
    internal sealed record WorkingObject(string Name, SectionView View, string? System, Vector3? Point, Quaternion Rotation);

    /// <summary>The ledger of the edit view for the worker of the mission checks. The ledger of an edit view does not
    /// change, so the worker can read it.</summary>
    private sealed class LedgerView(PatchLedger ledger) : IMissionLedger
    {
        public IReadOnlyList<string> ModsThatChangeFile(string path) =>
            ledger.ModsThatChangeFile(VfsPath.Normalize(path) ?? path);

        public IReadOnlyList<string> ModsThatChangeSection(string path, SectionIdentity section) =>
            ledger.ModsThatChangeSection(VfsPath.Normalize(path) ?? path, section);

        public string? ReplacedBy(string path) => ledger.ReplacedBy(VfsPath.Normalize(path) ?? path);
    }
}
