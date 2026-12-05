using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Ini;
using OpenLancer.Data.Overlay;
using OpenLancer.Data.Strings;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    private ItemIndex? items;

    /// <summary>The item files of the edit view: the ship, equipment, goods and market files.</summary>
    internal ItemIndex Items
    {
        get
        {
            RefreshFreelancerIni();
            return items ??= new ItemIndex(ItemIndex.ReadPaths(DataFiles), Table, () => CacheRevision);
        }
    }

    /// <summary>
    /// The section of the files of a kind with a nickname, or null when no section has it, or when more than one
    /// section has it (the engine then uses only one of them). Market sections have no nickname.
    /// </summary>
    public SectionRef? Find(ItemFileKind kind, string nickname) => Items.Find(kind, nickname);

    /// <summary>True when one or more sections of the files of a kind have the nickname. The engine has the item also
    /// when more than one section has the nickname: it uses one of them.</summary>
    public bool Has(ItemFileKind kind, string nickname) => Items.Named(kind, nickname).Count > 0;

    /// <summary>The sections of the files of a kind that are not child sections, in load order.</summary>
    public IReadOnlyList<SectionRef> List(ItemFileKind kind) => Items.List(kind);

    /// <summary>The sections that a relation links an item to, in load order. The list is empty when the item has no
    /// such link.</summary>
    public IReadOnlyList<SectionRef> Related(SectionRef item, ItemRelation relation) => Items.Related(item, relation);

    /// <summary>The <c>marketgood</c> lines of all market files that sell a good, in load order. A line of a
    /// <c>[BaseGood]</c> section that the active mod does not add is read-only (see <see cref="Get"/>).</summary>
    public IReadOnlyList<MarketLine> MarketLines(string good) => Items.MarketLines(good);

    /// <summary>
    /// The keys that the engine reads in a section, in declaration order. The list is empty when the editor does not
    /// know the schema of the section. The editor knows the schema of the item files, of <c>universe.ini</c>, of the
    /// star system files, of the base files, of the room files, of <c>mBases.ini</c> and of the nebula and asteroid
    /// field files.
    /// </summary>
    public IReadOnlyList<KeySchema> Schema(SectionRef target) => SchemaOf(target)?.Keys ?? [];

    /// <summary>What the engine reads from the lines of a name in a section, or null when the schema has no such
    /// key, or when the editor does not know the schema of the section.</summary>
    public KeySchema? Schema(SectionRef target, string name) => SchemaOf(target)?.Key(name);

    /// <summary>The keys that start a run of a chunked section, for example the <c>exclusion</c> lines of an
    /// <c>[Exclusion Zones]</c> section (see <see cref="SectionSchema.Delimiters"/>). Empty for another section, and when
    /// the editor does not know the schema of the section.</summary>
    internal IReadOnlyList<string> Delimiters(SectionRef target) => SchemaOf(target)?.Delimiters ?? [];

    /// <summary>
    /// The fast checks of a section: an unknown key, a missing required key, a key with one value given two times,
    /// a line with too few values, a value that the engine cannot read as the type of its key, a string that the
    /// engine reads as another integer, a text placeholder of the wrong kind or without text, and, in the item files,
    /// a nickname that another section of the same kind of file also has. The list is empty when the edit view has no
    /// such section, or when the editor does not know its schema. Each problem has the section as its
    /// <see cref="Diagnostic.Target"/>. A problem of the lines of a key also has the key as its
    /// <see cref="Diagnostic.Key"/>.
    /// </summary>
    public IReadOnlyList<Diagnostic> Check(SectionRef target) =>
        SchemaOf(target) is { } schema && TryFind(target, out var document, out var index)
            ? Check(target, schema, document, index)
            : [];

    /// <summary>The checks of <see cref="Check(SectionRef)"/> for a section whose schema and document the caller
    /// has.</summary>
    private List<Diagnostic> Check(SectionRef target, SectionSchema schema, EditDocument document, int index)
    {
        var section = document.Working[index];
        var problems = SectionChecks.Check(schema, section, target, document.IsBinary);
        if (ActiveMod != null && HasPlaceholder(section))
        {
            // The save refuses a placeholder without text (rule S8).
            foreach (var lines in section.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
            {
                problems.AddRange(lines.SelectMany(MissingPlaceholders).Distinct().Select(p =>
                    Diagnostic.Error(target.Path, $"{target.Id}: {MissingTextMessage(p)}") with
                    {
                        Target = target,
                        Key = lines.Key,
                    }));
            }
        }
        var key = target.Id.Key;
        if (Items.KindOf(target.Path) is { } kind && key != null && !SectionKeys.IsChild(target.Id.Type) &&
            Items.Named(kind, key) is { Count: > 1 } same)
        {
            problems.Add(Diagnostic.Warning(target.Path,
                $"{target.Id}: {same.Count} sections of the {kind.ToString().ToLowerInvariant()} files have this " +
                $"nickname, so the engine uses only one of them: {string.Join(", ", same.Select(s => s.Path))}.") with
            {
                Target = target,
            });
        }
        return problems;
    }

    private SectionSchema? SchemaOf(SectionRef target) =>
        Items.KindOf(target.Path) is { } kind
            ? SchemaCatalog.Section(ItemIndex.SchemaOf(kind), target.Id.Type)
            : Systems.SchemaOf(target.Path, target.Id.Type) ?? Bases.SchemaOf(target.Path, target.Id.Type) ??
              FieldFiles.SchemaOf(target.Path, target.Id.Type) ?? AudioSchemaOf(target.Path, target.Id.Type);

    /// <summary>The schema of a section type of a voices file or a sounds file, or null for another file or an unknown
    /// type. A new file of the active mod gets its schema when its <c>[Data]</c> line is in W, before the save.</summary>
    private SectionSchema? AudioSchemaOf(string path, string type) =>
        IsVoicesFile(path) ? SchemaCatalog.VoicesFileSection(type)
        : IsSoundsFile(path) ? SchemaCatalog.SoundsFileSection(type)
        : null;

    /// <summary>True when a value of a line of the section is a text placeholder. Most sections have no placeholder,
    /// so the check of rule S8 can skip them. This is important for the catch-up of a system in the scene, which
    /// checks each section of the system.</summary>
    private static bool HasPlaceholder(Section section)
    {
        foreach (var entry in section)
        {
            for (var i = 0; i < entry.Count; i++)
            {
                if (StringPlaceholder.TryParse(entry[i], out _))
                    return true;
            }
        }
        return false;
    }

    /// <summary>The <c>[Data]</c> lines that the active mod adds to <c>freelancer.ini</c>, or null until the first
    /// use.</summary>
    private FreelancerIniData? dataLines;

    /// <summary>The <c>freelancer.ini</c> of the lower layer, read at the first use.</summary>
    private Lazy<IniDocument?>? lowerFreelancerIni;

    /// <summary>The sections of W of <c>freelancer.ini</c>, with the state of the <c>[Data]</c> lines of the active mod
    /// that gave them. <c>Paths</c> holds the install path of the file of each line, and <c>Found</c> tells if W had
    /// each file.</summary>
    private (FreelancerIniState? State, string?[] Paths, bool[] Found, IReadOnlyList<Section> Sections)? freelancerIni;

    /// <summary>The <c>[Data]</c> lines that the active mod adds to <c>freelancer.ini</c> (see
    /// <see cref="FreelancerIniData"/>), or null without an active mod. The session reads the patch at the first
    /// use.</summary>
    internal FreelancerIniData? DataLines
    {
        get
        {
            if (ActiveMod is not { } active)
                return null;
            if (dataLines == null)
            {
                // The fingerprint first: a change of the lower file after it shows at the save.
                inputs.Remember(ModOverlay.FreelancerIniPath, lower);
                dataLines = FreelancerIniData.Open(active);
            }
            return dataLines;
        }
    }

    /// <summary>The sections of W of <c>freelancer.ini</c> (see <see cref="RefreshFreelancerIni"/>).</summary>
    private IReadOnlyList<Section> FreelancerIni => RefreshFreelancerIni();

    /// <summary>
    /// The sections of W of <c>freelancer.ini</c>. When the editor can change the <c>[Data]</c> lines of the active mod,
    /// W is the file of the lower layer with these lines, as the merge adds them. The merge refuses a line whose file
    /// W does not have, so W does not have that line. Without an active mod, and when the editor cannot change the
    /// lines, W is the file of the edit view.
    /// </summary>
    /// <remarks>
    /// The cache keeps W for the state of the lines and for the files that W has. Each path that restores a state (a
    /// command, an undo, a redo, a step of a batch, a save) puts a state into the lines. A state with other lines makes
    /// W again at the next read, with no hook in each path. A state with the same lines keeps W, for example after a
    /// change that adds a line and removes it again. When W changes, the caches that read the <c>[Data]</c> lines read
    /// them again: the files of each role, the data lists and the item index. The system files read only the
    /// <c>universe</c> line, which the editor does not change (see <see cref="FreelancerIniData.EditableKeys"/>). The
    /// other readers read only the data path.
    /// </remarks>
    private IReadOnlyList<Section> RefreshFreelancerIni()
    {
        var data = DataLines is { Refusal: null } editable ? editable : null;
        if (freelancerIni is var (state, paths, found, sections) && Equals(state, data?.State) &&
            SameFiles(paths, found))
            return sections;
        paths = data?.Lines.Select(l => LowerDataPath(l.Path)).ToArray() ?? [];
        found = paths.Select(p => p != null && HasFile(p)).ToArray();
        sections = data == null ? ReadFreelancerIni() : MergeDataLines(data);
        freelancerIni = (data?.State, paths, found, sections);
        dataFiles = null;
        lists = null;
        items = null;
        return sections;
    }

    /// <summary>True when W has each file of the lines as it had them when the cache made W.</summary>
    private bool SameFiles(string?[] paths, bool[] found)
    {
        for (var i = 0; i < paths.Length; i++)
        {
            if ((paths[i] is { } path && HasFile(path)) != found[i])
                return false;
        }
        return true;
    }

    /// <summary>The <c>freelancer.ini</c> of the lower layer with the <c>[Data]</c> lines of the active mod, as the
    /// merge gives it. The file test reads W, so an unsaved new file counts.</summary>
    private IReadOnlyList<Section> MergeDataLines(FreelancerIniData data)
    {
        if (LowerFreelancerIni?.Clone() is not { } document)
            return [];
        var diagnostics = new List<Diagnostic>();
        IniPatcher.ApplyDataAppend(document, data.Patch(), new PatchContext(ActiveMod!.Id, ModOverlay.FreelancerIniPath,
            ModOverlay.FreelancerIniPath, null, new PatchLedger(), diagnostics), DataLineFileExists);
        return document.Sections;
    }

    /// <summary>The <c>freelancer.ini</c> of the lower layer, or null when the lower layer has no such file or the file
    /// does not parse. The caller must not change it.</summary>
    private IniDocument? LowerFreelancerIni => (lowerFreelancerIni ??= new Lazy<IniDocument?>(() =>
    {
        try
        {
            return lowerView.Document(ModOverlay.FreelancerIniPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    })).Value;

    /// <summary>The install path of a path relative to the data folder of the lower <c>freelancer.ini</c>, or null
    /// when it has no data path.</summary>
    private string? LowerDataPath(string relative) =>
        LowerFreelancerIni is { } ini ? DataPaths.Resolve(ini.Sections, relative) : null;

    /// <summary>True when W has the file of a <c>[Data]</c> line: a path relative to the data folder. An unsaved new
    /// file counts, and a file that W deleted does not.</summary>
    private bool DataLineFileExists(string relative) => LowerDataPath(relative) is { } path && HasFile(path);

    /// <summary>Refuses a new <c>[Data]</c> line that the merge refuses: a line that <c>[Data]</c> of W already has,
    /// with the same key and the same path, and a line whose file W does not have.</summary>
    /// <exception cref="InvalidOperationException">The merge refuses the line.</exception>
    internal void CheckNewDataLine(DataLine line)
    {
        var known = FreelancerIni.Where(s => s.Name.Equals("Data", StringComparison.OrdinalIgnoreCase))
            .SelectMany(s => s)
            .Any(e => e.Name.Equals(line.Key, StringComparison.OrdinalIgnoreCase) && e.Count > 0 &&
                      FreelancerIniData.SamePath(e[0].ToString(), line.Path));
        if (known)
            throw new InvalidOperationException($"freelancer.ini already reads {line.Path}.");
        if (!DataLineFileExists(line.Path))
        {
            throw new InvalidOperationException(
                $"The game data, the mods and the unsaved edits have no file {line.Path} in the data folder. Make the " +
                "file first, then add its line.");
        }
    }

    /// <summary>The errors of the save gate for the <c>[Data]</c> lines of the active mod whose file W does not have,
    /// for example after the delete of the file. The merge refuses such a line at the next load.</summary>
    private IEnumerable<Diagnostic> DataLineErrors()
    {
        if (DataLines is not { Refusal: null } data)
            yield break;
        foreach (var line in data.Lines.Where(l => !DataLineFileExists(l.Path)))
        {
            // The editor removes only the lines of its own keys. A line of another key needs a change by hand.
            var remedy = FreelancerIniData.EditableKeys.Contains(line.Key, StringComparer.OrdinalIgnoreCase)
                ? "Make the file again, or remove the line."
                : $"Make the file again, or remove the line from the patch of {ModOverlay.FreelancerIniPath} and open " +
                  "the profile again.";
            yield return Diagnostic.Error(ModOverlay.FreelancerIniPath,
                $"The [Data] line {line.Key} = {line.Path} of the active mod names a file that does not exist. The " +
                $"merge refuses the line when the profile loads, so the game does not read the file. {remedy}");
        }
    }

    /// <summary>The sections of the <c>freelancer.ini</c> of the edit view, or none when it has no such file.</summary>
    private IReadOnlyList<Section> ReadFreelancerIni()
    {
        var fs = EditView.CreateFileSystem();
        if (!fs.FileExists(ModOverlay.FreelancerIniPath))
            return [];
        var bytes = fs.ReadAllBytes(ModOverlay.FreelancerIniPath);
        return IniDocument.Parse(ModOverlay.FreelancerIniPath, bytes).Sections;
    }

    /// <summary>The document of an install path, or null when the edit view has no such INI file. It opens the file at
    /// its first use.</summary>
    internal EditDocument? OpenDocument(string path) => TryDocument(path, out var document) ? document : null;

    /// <summary>The install path of an open INI file in the letter case that the session stores (section 4.0.7 of the
    /// M6b design), or the path itself when the file is not open. It opens no file. For example, a path that
    /// <c>freelancer.ini</c> spells in lowercase gives the letter case of the files.</summary>
    internal string StoredPath(string path) =>
        InstallPaths.TryParse(path) is { } normal && documents.TryGetValue(normal, out var document) ? document.Path : path;
}
