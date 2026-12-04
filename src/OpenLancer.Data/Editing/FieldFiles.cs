using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using LibreLancer.Data.Schema.Universe;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;

namespace OpenLancer.Data.Editing;

/// <summary>
/// The nebula files and the asteroid field files of the edit view, and their owners (milestone M3): each
/// <c>[Nebula]</c> and <c>[Asteroids]</c> section of a system file names its file with its last <c>file</c> line,
/// relative to the data folder. The system files whose sections name a file are its owners. A hole line of a file names a
/// zone of an owner.
/// </summary>
/// <remarks>
/// <para>The map reads a system file from W when the session has its document open, else from the edit view. So the
/// first use opens no document. It keeps the result of each file until the state of the file changes: W of an open
/// document, or the edit view, which changes only with a save. So a change of a <c>file</c> line changes the
/// files.</para>
/// <para>Retail has 259 such sections in the 53 system files. They name 208 files, and one file has owners in two
/// systems.</para>
/// </remarks>
internal sealed class FieldFiles(EditSession session, Func<IReadOnlyList<Section>> freelancerIni)
{
    private const string FileKey = "file";

    private const string NebulaType = "Nebula";
    private const string AsteroidsType = "Asteroids";

    /// <summary>The section types of the system files that name a file.</summary>
    private static readonly string[] Types = [NebulaType, AsteroidsType];

    private readonly Dictionary<string, (object? State, List<(string Type, string Path, SectionIdentity Id)> Files)> perFile =
        new(VfsPath.Comparer);

    private int revision = int.MinValue;
    private (string Path, object? State)[] read = [];
    private Result result = Result.Empty;

    /// <summary>An object that changes when the files or their owners change. A cache that depends on the owners
    /// compares it by reference.</summary>
    public object State
    {
        get
        {
            Refresh();
            return result;
        }
    }

    /// <summary>The files that the sections of a type name, <c>Nebula</c> or <c>Asteroids</c>, in the order of the
    /// system files and their sections, without repeats.</summary>
    public IReadOnlyList<string> Files(string type)
    {
        Refresh();
        return result.Files.GetValueOrDefault(type) ?? [];
    }

    /// <summary>True when a section of the type names the file.</summary>
    public bool Contains(string type, string path)
    {
        Refresh();
        return VfsPath.Normalize(path) is { } normal && result.Sets.TryGetValue(type, out var set) && set.Contains(normal);
    }

    /// <summary>The system files whose <c>[Nebula]</c> or <c>[Asteroids]</c> sections name the file, in the order of the
    /// system files, without repeats. Empty for another file.</summary>
    public IReadOnlyList<string> OwnersOf(string path)
    {
        Refresh();
        return VfsPath.Normalize(path) is { } normal ? result.Owners.GetValueOrDefault(normal) ?? [] : [];
    }

    /// <summary>
    /// The sections that name a file: each <c>[Nebula]</c> and <c>[Asteroids]</c> section whose last <c>file</c> line
    /// names it, in the order of the system files and their sections. A file with two or more users is shared, as a
    /// Unity material is shared by its renderers. Empty for another file.
    /// </summary>
    public IReadOnlyList<SectionRef> UsersOf(string path)
    {
        Refresh();
        return VfsPath.Normalize(path) is { } normal ? result.Users.GetValueOrDefault(normal) ?? [] : [];
    }

    /// <summary>
    /// The schema of a section type of a nebula or asteroid field file, or null for another file or an unknown type. A
    /// file that a <c>[Nebula]</c> names gets the sections of the engine class <see cref="Nebula"/>. A file that an
    /// <c>[Asteroids]</c> names gets the sections of <see cref="AsteroidField"/>. The map reads W of an open system
    /// file. So a new <c>[Nebula]</c> that names a new file of the mod gives that file its schema before the save.
    /// </summary>
    /// <remarks>Retail reads a <c>[Lightning]</c> section of a nebula file, and the engine does not read it. Its schema
    /// has the types that the retail games read (see <see cref="VolumeSection.RetailSchema"/>).</remarks>
    public SectionSchema? SchemaOf(string path, string type) =>
        Contains(NebulaType, path) ? SchemaCatalog.Section(typeof(Nebula), type) ?? VolumeSections.Find(true, type)?.RetailSchema
        : Contains(AsteroidsType, path) ? SchemaCatalog.Section(typeof(AsteroidField), type) ??
                                          VolumeSections.Find(false, type)?.RetailSchema
        : null;

    /// <summary>True when a <c>[Nebula]</c> or an <c>[Asteroids]</c> section names the file.</summary>
    public bool IsVolumeFile(string path) => Contains(NebulaType, path) || Contains(AsteroidsType, path);

    /// <summary>
    /// True when a path names a whole file of the active mod: a file below the folder of the active mod (see
    /// <see cref="ContentPaths.IsOwnFile"/>). The editor edits such a file as a whole, so a change of it changes no
    /// file of the base game or of a lower mod. False without an active mod.
    /// </summary>
    public bool IsOwnFile(string path) => session.ActiveMod is { } active && ContentPaths.IsOwnFile(path, active.Id);

    private void Refresh()
    {
        if (revision == session.CacheRevision)
            return;
        revision = session.CacheRevision;
        var systems = session.Systems.Files;
        if (read.Length == systems.Count &&
            read.Zip(systems).All(p => VfsPath.Comparer.Equals(p.First.Path, p.Second) &&
                                       ReferenceEquals(StateOf(p.Second), p.First.State)))
            return;
        FileSystem? view = null;
        var ini = freelancerIni();
        var used = new List<(string, object?)>();
        var files = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var sets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var owners = new Dictionary<string, List<string>>(VfsPath.Comparer);
        var users = new Dictionary<string, List<SectionRef>>(VfsPath.Comparer);
        foreach (var system in systems)
        {
            var state = StateOf(system);
            used.Add((system, state));
            if (!perFile.TryGetValue(system, out var known) || !ReferenceEquals(known.State, state))
            {
                IReadOnlyList<Section> sections;
                if (state is IReadOnlyList<Section> working)
                    sections = working;
                else
                {
                    view ??= session.EditView.CreateFileSystem();
                    sections = view.FileExists(system) ? IniDocument.Parse(system, view.ReadAllBytes(system)).Sections : [];
                }
                known = (state, Named(sections, ini).ToList());
                perFile[system] = known;
            }
            foreach (var (type, path, id) in known.Files)
            {
                if (!users.TryGetValue(path, out var named))
                    users[path] = named = [];
                named.Add(new SectionRef(system, id));
                if (!sets.TryGetValue(type, out var set))
                {
                    sets[type] = set = new HashSet<string>(VfsPath.Comparer);
                    files[type] = [];
                }
                if (set.Add(path))
                    files[type].Add(path);
                if (!owners.TryGetValue(path, out var of))
                    owners[path] = of = [];
                if (!of.Contains(system, VfsPath.Comparer))
                    of.Add(system);
            }
        }
        read = used.ToArray();
        var next = new Result(files.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.OrdinalIgnoreCase),
            sets, owners.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, VfsPath.Comparer),
            users.ToDictionary(p => p.Key, p => (IReadOnlyList<SectionRef>)p.Value, VfsPath.Comparer));
        // An edit of another line of a system file keeps the result, so the caches of the owners stay.
        if (!next.SameAs(result))
            result = next;
    }

    /// <summary>The state of a system file for the map: W of its document when the session has it open, else the edit
    /// view.</summary>
    private object? StateOf(string path) => session.OpenedDocument(path) is { } document ? document.Working : session.EditView;

    /// <summary>The files that the <c>[Nebula]</c> and <c>[Asteroids]</c> sections of a system file name, in order,
    /// with the section that names each.</summary>
    private static IEnumerable<(string Type, string Path, SectionIdentity Id)> Named(IReadOnlyList<Section> sections,
        IReadOnlyList<Section> ini)
    {
        SectionIdentity[]? ids = null;
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (Types.FirstOrDefault(t => t.Equals(section.Name, StringComparison.OrdinalIgnoreCase)) is not { } type)
                continue;
            var file = section.LastOrDefault(e => e.Name.Equals(FileKey, StringComparison.OrdinalIgnoreCase) && e.Count > 0)?
                [0].ToString();
            if (file != null && DataPaths.Resolve(ini, file.Trim()) is { } path)
                yield return (type, path, (ids ??= SectionIdentity.Identify(sections))[i]);
        }
    }

    private sealed record Result(
        IReadOnlyDictionary<string, IReadOnlyList<string>> Files,
        IReadOnlyDictionary<string, HashSet<string>> Sets,
        IReadOnlyDictionary<string, IReadOnlyList<string>> Owners,
        IReadOnlyDictionary<string, IReadOnlyList<SectionRef>> Users)
    {
        public static readonly Result Empty = new(new Dictionary<string, IReadOnlyList<string>>(),
            new Dictionary<string, HashSet<string>>(), new Dictionary<string, IReadOnlyList<string>>(),
            new Dictionary<string, IReadOnlyList<SectionRef>>());

        /// <summary>True when both results have the same files in the same order, with the same owners and the same
        /// users.</summary>
        public bool SameAs(Result other) =>
            Same(Files, other.Files) && Same(Owners, other.Owners) &&
            Users.Count == other.Users.Count &&
            Users.All(p => other.Users.TryGetValue(p.Key, out var named) && named.SequenceEqual(p.Value));

        private static bool Same(IReadOnlyDictionary<string, IReadOnlyList<string>> a,
            IReadOnlyDictionary<string, IReadOnlyList<string>> b) =>
            a.Count == b.Count &&
            a.All(p => b.TryGetValue(p.Key, out var other) && other.SequenceEqual(p.Value, VfsPath.Comparer));
    }
}
