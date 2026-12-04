using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Ini;
using OpenLancer.Data.IO;
using OpenLancer.Data.Mods;
using OpenLancer.Data.Strings;

namespace OpenLancer.Data.Editing;

public sealed partial class EditSession
{
    /// <summary>The text of the active mod with the edits, for the tests.</summary>
    internal ModText CurrentText => text;

    /// <summary>
    /// The sections of the active mod that hold each text placeholder in a value. A section of a file that the
    /// session opened comes from W, so it shows the edits. A null section is a line of a file of the active mod that
    /// the session did not open, or that the active mod replaces with a whole file.
    /// </summary>
    internal ILookup<StringPlaceholder, SectionRef?> TextUses()
    {
        var uses = new List<(StringPlaceholder Placeholder, SectionRef? Section)>();
        foreach (var document in documents.Values.Where(d => d.ReadOnlyReason == null))
        {
            for (var i = 0; i < document.Working.Count; i++)
            {
                var section = new SectionRef(document.Path, document.IdentityAt(i));
                uses.AddRange(document.Working[i].SelectMany(Placeholders).Select(p => (p, (SectionRef?)section)));
            }
        }
        if (ActiveMod != null)
        {
            var read = ResolvedLines(ActiveMod, path => documents.TryGetValue(path, out var d) && d.ReadOnlyReason == null);
            uses.AddRange(read.SelectMany(line => Placeholders(line.Entry)).Select(p => (p, (SectionRef?)null)));
        }
        return uses.ToLookup(u => u.Placeholder, u => u.Section);
    }

    /// <summary>
    /// True when a number is in the id range of the generated text DLL of the lower layer or of the edit view (rule
    /// S8). Such a number is the id of a text of a mod. The id comes from the position of the text in the DLL, so it
    /// changes when a mod adds text, and only a placeholder refers to the text for good.
    /// </summary>
    internal bool IsModTextId(int id) =>
        Local(lowerView.StringIds, id) != null || Local(EditView.StringIds, id) != null;

    /// <summary>The text of a mod that an id of the generated text DLL gives in the edit view, with its kind, or
    /// null.</summary>
    internal (StringKind Kind, string Text)? ModTextOf(int id) =>
        Lookup(lowerView.StringIds, id) ?? Lookup(EditView.StringIds, id);

    /// <summary>
    /// A test that stays true until an edit, an undo or a redo changes W of an INI file, an editor file of the mod, a
    /// binary file of the mod, the <c>[Data]</c> lines of the mod or the text. An edit that was made from the edit view
    /// uses it to refuse to run on a newer state, because it would undo the changes in between. An example is a voice
    /// plan that holds the new bytes of a whole bank. A change of a cutscene does not change such an edit. A save keeps
    /// the test true, because W after a save has the same content.
    /// </summary>
    internal Func<bool> Snapshot()
    {
        var states = SnapshotFiles().ToDictionary(f => f.File, f => f.File.State);
        var textNow = text;
        return () => ReferenceEquals(text, textNow) && SnapshotFiles().All(f =>
            ReferenceEquals(f.File.State, states.TryGetValue(f.File, out var state) ? state : f.Initial));
    }

    /// <summary>The open files that <see cref="Snapshot"/> compares, each with its state at the open. A save opens
    /// each saved file again at its saved state.</summary>
    private IEnumerable<(IEditFile File, IFileState Initial)> SnapshotFiles() =>
        documents.Values.Select(d => ((IEditFile)d, (IFileState)d.Initial))
            .Concat(modFiles.Values.Select(d => ((IEditFile)d, (IFileState)d.Initial)))
            .Concat(modAssets.Values.Select(d => ((IEditFile)d, (IFileState)d.Initial)))
            .Concat(dataLines is { } data ? [((IEditFile)data, (IFileState)data.Initial)] : []);

    /// <summary>The text placeholders in the values of a line, as the merge finds them.</summary>
    private static IEnumerable<StringPlaceholder> Placeholders(Entry entry)
    {
        foreach (var value in entry)
        {
            if (StringPlaceholder.TryParse(value, out var placeholder))
                yield return placeholder;
        }
    }

    /// <summary>
    /// The lines of the INI patches and the whole INI files of a mod on disk, in which the merge resolves each text
    /// placeholder: each line of a whole file, and each line of a patch except its directives. A file that cannot be
    /// read or parsed has no lines here, because the merge reports it. Other files have no lines here. For example, the
    /// merge of a THN patch does not resolve placeholders.
    /// </summary>
    /// <param name="skip">True for an install path whose patch or whole file the caller does not want.</param>
    private static IEnumerable<(string File, Section Section, Entry Entry)> ResolvedLines(Mod mod,
        Func<string, bool> skip)
    {
        var files = mod.Patches.Where(p => !skip(p.Key)).Select(p => (Path: p.Key, File: p.Value, Patch: true))
            .Concat(mod.Files.Where(f => !skip(f.Key)).Select(f => (Path: f.Key, File: f.Value, Patch: false)))
            .Where(f => f.Path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase));
        foreach (var (_, file, isPatch) in files)
        {
            IReadOnlyList<Section> sections;
            try
            {
                sections = IniDocument.Parse(file, File.ReadAllBytes(file)).Sections;
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var section in sections)
            {
                foreach (var entry in section)
                {
                    if (!isPatch || !entry.Name.StartsWith(IniPatcher.DirectivePrefix, StringComparison.OrdinalIgnoreCase))
                        yield return (file, section, entry);
                }
            }
        }
    }

    /// <summary>The local id of an id in the range of the generated text DLL, or null.</summary>
    private static int? Local(StringIds ids, int id) =>
        id - ids.DllIndex * 65536 is var local and >= 1 and <= StringIds.MaxEntries ? local : null;

    private static (StringKind Kind, string Text)? Lookup(StringIds ids, int id) =>
        Local(ids, id) is not { } local ? null
        : ids.Strings.TryGetValue(local, out var text) ? (StringKind.String, text)
        : ids.Infocards.TryGetValue(local, out text) ? (StringKind.Infocard, text)
        : null;
}
