using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Overlay;

namespace OpenLancer.Data.Editing;

/// <summary>A <c>[Data]</c> line of <c>freelancer.ini</c>: its key, for example <c>voices</c>, and the path of its file
/// relative to the data folder, for example <c>MODS\my-mod\AUDIO\voices.ini</c>.</summary>
internal readonly record struct DataLine(string Key, string Path);

/// <summary>The state of the <c>[Data]</c> lines of the active mod: the lines in their order. Two states with the same
/// lines are equal, so a change that adds a line and removes it again changes no state.</summary>
internal sealed class FreelancerIniState(ImmutableArray<DataLine> lines) : IFileState, IEquatable<FreelancerIniState>
{
    public static readonly FreelancerIniState Empty = new([]);

    public ImmutableArray<DataLine> Lines { get; } = lines;

    public bool Equals(FreelancerIniState? other) => other != null && Lines.SequenceEqual(other.Lines);

    public override bool Equals(object? obj) => Equals(obj as FreelancerIniState);

    public override int GetHashCode() => Lines.Length;
}

/// <summary>
/// The <c>[Data]</c> lines that the active mod adds to <c>freelancer.ini</c> (see "freelancer.ini" in
/// <c>docs/MOD_FORMAT.md</c>). They are the content of the patch <c>patches\EXE\freelancer.ini</c> of the mod. The
/// file is a file of the edit session, so the edit history and the save cover it, as they cover the other patches.
/// </summary>
/// <remarks>
/// <para>An <see cref="EditDocument"/> cannot hold these lines. <c>[Data]</c> has no key, and it has many lines with the
/// same name. So the editor keeps the lines as a list, and it writes the patch text itself.</para>
/// <para>In the session, the key of the file is <see cref="Key"/>, not the install path of <c>freelancer.ini</c>. The
/// session keeps a read-only <see cref="EditDocument"/> at that install path when a view opens the file. An install path
/// cannot hold a <c>:</c>, so the two keys never collide.</para>
/// <para>The editor adds and removes only the lines of the keys of <see cref="EditableKeys"/>. A reader of another key,
/// for example the reader of the <c>universe</c> line, reads <c>freelancer.ini</c> only once in a session.</para>
/// </remarks>
internal sealed class FreelancerIniData : IEditFile
{
    /// <summary>The start of the key of the file in the session.</summary>
    public const string KeyPrefix = "data:";

    /// <summary>The key of the file in the session.</summary>
    public const string Key = KeyPrefix + ModOverlay.FreelancerIniPath;

    /// <summary>The detail code of the refusal for a mod of format version 1, which cannot patch
    /// <c>freelancer.ini</c>.</summary>
    public const string FormatTooOld = "FormatTooOld";

    /// <summary>The keys of the lines that the editor adds and removes: the voices file and the sounds file of the
    /// mod.</summary>
    public static readonly IReadOnlyList<string> EditableKeys = ["voices", "sounds"];

    private const string DataSection = "Data";

    private FreelancerIniState state;

    private FreelancerIniData(FreelancerIniState state, string? sourceHash, EditError? refusal)
    {
        this.state = state;
        Initial = state;
        SourceHash = sourceHash;
        Refusal = refusal;
    }

    /// <summary>The key of the file in the session (see <see cref="Key"/>).</summary>
    public string Path => Key;

    public FreelancerIniState State => state;

    IFileState IEditFile.State => state;

    /// <summary>The state when the session opened the file, or after the last save.</summary>
    public FreelancerIniState Initial { get; }

    /// <summary>The lines in their order.</summary>
    public ImmutableArray<DataLine> Lines => state.Lines;

    /// <summary>The hash of the patch file on disk when the session read it (see <see cref="ContentHash"/>), or null
    /// when it did not exist.</summary>
    public string? SourceHash { get; }

    /// <summary>Why the editor cannot change the lines, or null. Then the session reads <c>freelancer.ini</c> from the
    /// edit view, and the lines have no effect.</summary>
    public EditError? Refusal { get; }

    /// <summary>True when a save writes or deletes the patch.</summary>
    public bool HasChanges => !state.Equals(Initial);

    /// <summary>The bytes that a save writes, or null when there are no lines. A save then deletes the patch.</summary>
    public byte[]? Bytes => state.Lines.IsEmpty ? null : IniDocument.TextEncoding.GetBytes(TextOf(state.Lines));

    /// <summary>The sections of the patch that the lines give, for <see cref="IniPatcher.ApplyDataAppend"/>. Empty when
    /// there are no lines.</summary>
    public IReadOnlyList<Section> Patch() =>
        Bytes is { } bytes ? IniDocument.Parse(ModOverlay.FreelancerIniPath, bytes).Sections : [];

    /// <summary>The index of a line with the key and the path, or -1. The key and the path compare without letter case,
    /// and the path with either separator, as the merge compares them.</summary>
    public int IndexOf(string key, string path)
    {
        for (var i = 0; i < state.Lines.Length; i++)
        {
            if (state.Lines[i].Key.Equals(key, StringComparison.OrdinalIgnoreCase) && SamePath(state.Lines[i].Path, path))
                return i;
        }
        return -1;
    }

    public void Restore(FreelancerIniState restored) => state = restored;

    void IEditFile.Restore(IFileState restored) => Restore((FreelancerIniState)restored);

    /// <summary>True for the key of the file in the session.</summary>
    public static bool IsKey(string key) => key.StartsWith(KeyPrefix, StringComparison.Ordinal);

    /// <summary>True when two data paths name the same file: the same text without letter case, with either
    /// separator.</summary>
    public static bool SamePath(string a, string b) =>
        string.Equals(a.Trim().Replace('/', '\\'), b.Trim().Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The patch text of lines: one <c>[Data]</c> section with <c>ol.append = true</c> and the lines in their order.
    /// Each line ends with CRLF.
    /// </summary>
    public static string TextOf(IEnumerable<DataLine> lines)
    {
        var text = new StringBuilder();
        text.Append('[').Append(DataSection).Append("]\r\n");
        text.Append(IniPatcher.DirectiveAppend).Append(" = true\r\n");
        foreach (var line in lines)
            text.Append(line.Key).Append(" = ").Append(line.Path).Append("\r\n");
        return text.ToString();
    }

    /// <summary>
    /// Reads the lines of the active mod. The editor cannot change them when the mod has format version 1, when it
    /// replaces <c>freelancer.ini</c> with a whole file, or when its patch is not a patch of <c>[Data]</c> lines (see
    /// <see cref="Refusal"/>).
    /// </summary>
    public static FreelancerIniData Open(Mod active)
    {
        if (active.Manifest.FormatVersion < 2)
        {
            return new FreelancerIniData(FreelancerIniState.Empty, null, new EditError(EditErrorKind.Refused,
                FormatTooOld, "The mod uses formatVersion 1. A voice needs a [Data] line in freelancer.ini, and only " +
                              "formatVersion 2 can add one. Set formatVersion to 2 in mod.json."));
        }
        if (active.Files.ContainsKey(ModOverlay.FreelancerIniPath))
        {
            return ReadOnly("The active mod replaces freelancer.ini with a whole file in its files folder. The editor " +
                            "cannot add a [Data] line to that file. Add the line yourself.");
        }
        if (!active.Patches.TryGetValue(ModOverlay.FreelancerIniPath, out var patchFile))
            return new FreelancerIniData(FreelancerIniState.Empty, null, null);
        byte[] bytes;
        try
        {
            bytes = SharedFile.ReadAllBytes(patchFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ReadOnly($"The editor cannot read the patch of freelancer.ini: {e.Message}");
        }
        return From(patchFile, bytes);
    }

    /// <summary>The file that the bytes of a save give, so that its state is what a reload gives.</summary>
    public FreelancerIniData Reopen(byte[]? content) =>
        content == null ? new FreelancerIniData(FreelancerIniState.Empty, null, null) : From(ModOverlay.FreelancerIniPath, content);

    private static FreelancerIniData From(string source, byte[] bytes)
    {
        IReadOnlyList<Section> sections;
        try
        {
            sections = IniDocument.Parse(source, bytes).Sections;
        }
        catch (Exception e) when (e is InvalidDataException or FormatException)
        {
            return ReadOnly($"The editor cannot read the patch of freelancer.ini: {e.Message}");
        }
        var hash = ContentHash.Of(bytes);
        if (sections.Count == 0)
            return new FreelancerIniData(FreelancerIniState.Empty, hash, null);
        if (!IniPatcher.IsDataAppend(sections))
        {
            return ReadOnly($"The patch of freelancer.ini of the active mod has other changes than [Data] lines with " +
                            $"{IniPatcher.DirectiveAppend} = true. The merge does not use it. Correct the patch first.", hash);
        }
        var lines = ImmutableArray.CreateBuilder<DataLine>();
        foreach (var entry in sections.SelectMany(s => s))
        {
            if (entry.Name.Equals(IniPatcher.DirectiveAppend, StringComparison.OrdinalIgnoreCase))
                continue;
            if (entry.Count != 1 || entry[0].ToString().Trim() is not { Length: > 0 } value)
            {
                return ReadOnly($"The line {entry.Name} of the patch of freelancer.ini of the active mod has no data " +
                                "path. Correct the patch first.", hash);
            }
            lines.Add(new DataLine(entry.Name, value));
        }
        return new FreelancerIniData(new FreelancerIniState(lines.ToImmutable()), hash, null);
    }

    private static FreelancerIniData ReadOnly(string reason, string? hash = null) =>
        new(FreelancerIniState.Empty, hash, new EditError(EditErrorKind.Refused, EditPlan.PlanRefused, reason));

    /// <summary>
    /// Adds a <c>[Data]</c> line to the patch of <c>freelancer.ini</c> of the active mod. The line goes after the last
    /// line of its key, as the merge puts it. The change is structural, so the views read their lists again.
    /// </summary>
    /// <remarks>When it runs, the command throws an <see cref="EditException"/> with the detail
    /// <see cref="FormatTooOld"/> for a mod of format version 1, and for each other reason in <see cref="Refusal"/>.
    /// It throws an <see cref="InvalidOperationException"/> when <c>[Data]</c> of W already has the line, or when W has
    /// no file at the path. An unsaved new file counts.</remarks>
    /// <param name="key">A key of <see cref="EditableKeys"/>.</param>
    /// <param name="path">The path of the file relative to the data folder (see
    /// <see cref="ContentPaths.DataValue"/>).</param>
    /// <exception cref="ArgumentException">The key is not in <see cref="EditableKeys"/>, or the path is
    /// empty.</exception>
    public static EditCommand AddLine(string key, string path)
    {
        var line = Line(key, path);
        return new AddLineCommand(line);
    }

    /// <summary>Removes a <c>[Data]</c> line that the active mod adds to <c>freelancer.ini</c>. A save deletes the patch
    /// when no line stays. The change is structural, so the views read their lists again.</summary>
    /// <remarks>When it runs, the command throws an <see cref="EditException"/> for each reason in
    /// <see cref="Refusal"/>. It throws an <see cref="InvalidOperationException"/> when the active mod does not add the
    /// line, for example for a line of the base game or of a lower mod.</remarks>
    /// <exception cref="ArgumentException">The key is not in <see cref="EditableKeys"/>, or the path is
    /// empty.</exception>
    public static EditCommand RemoveLine(string key, string path)
    {
        var line = Line(key, path);
        return new RemoveLineCommand(line);
    }

    private static DataLine Line(string key, string path)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(path);
        var known = EditableKeys.FirstOrDefault(k => k.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase)) ??
                    throw new ArgumentException(
                        $"The editor changes only the [Data] lines {string.Join(" and ", EditableKeys)} of freelancer.ini. " +
                        $"It cannot change a line {key}.", nameof(key));
        var value = path.Trim();
        if (value.Length == 0 || value.Any(char.IsControl) || value.Contains(';'))
            throw new ArgumentException($"'{path}' is not a data path. Give the path of a file relative to the data folder.",
                nameof(path));
        return new DataLine(known, value);
    }

    private sealed class AddLineCommand(DataLine line) : EditCommand($"Add {line.Key} line")
    {
        internal override void Run(EditSession.CommandScope scope)
        {
            var data = scope.DataLines();
            scope.Session.CheckNewDataLine(line);
            var lines = data.Lines;
            var after = lines.ToList().FindLastIndex(l => l.Key.Equals(line.Key, StringComparison.OrdinalIgnoreCase));
            data.Restore(new FreelancerIniState(after < 0 ? lines.Add(line) : lines.Insert(after + 1, line)));
            scope.NoteStructural();
        }
    }

    private sealed class RemoveLineCommand(DataLine line) : EditCommand($"Remove {line.Key} line")
    {
        internal override void Run(EditSession.CommandScope scope)
        {
            var data = scope.DataLines();
            var index = data.IndexOf(line.Key, line.Path);
            if (index < 0)
            {
                throw new InvalidOperationException(
                    $"The active mod does not add the line {line.Key} = {line.Path} to freelancer.ini. The editor removes " +
                    "only a line that the active mod adds.");
            }
            data.Restore(new FreelancerIniState(data.Lines.RemoveAt(index)));
            scope.NoteStructural();
        }
    }
}
