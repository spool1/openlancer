using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LibreLancer.Data.Ini;
using LibreLancer.Data.IO;
using LibreLancer.Data.Schema.MissionLists;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using ListLink = LibreLancer.Data.Schema.MissionLists.MissionLink;

namespace OpenLancer.Data.Missions;

/// <summary>A story window with its plain name and the story mission that starts after it.</summary>
/// <param name="Window">The window of the engine table: its list value and its story stage.</param>
/// <param name="Label">The plain name, for example "After Mission 3" or "After the story".</param>
/// <param name="Next">The slot of the story mission that starts next, or null after the story.</param>
public sealed record StoryWindow(MissionWindow Window, string Label, StorySlot? Next)
{
    /// <summary>The worth gap of the window: the credits that the worth of the player must grow by before the story
    /// starts its next mission. Null after the story, because that window stays open.</summary>
    public int? WorthGap { get; init; }

    /// <summary>The name of the window row of the story order, with the stage, for example "Free time after Mission 1
    /// (stage 5)" or "After the story (stage 42)".</summary>
    public required string Title { get; init; }
}

/// <summary>
/// One mission list: its path, its mod and the read of each of its <c>[OLMission]</c> sections. An offer text of a list
/// of W keeps its placeholder, and the edit view gives a text id for a placeholder that has a text. So a command that
/// edits a link must take its fields from the sections of W, or a write changes each placeholder into a text id.
/// </summary>
/// <param name="Path">The install path of the list.</param>
/// <param name="Mod">The mod folder of the list, below <c>DATA\MODS</c>.</param>
/// <param name="Sections">The read of each <c>[OLMission]</c> section in file order, also of a section that the engine
/// reader skips.</param>
public sealed record MissionListFile(string Path, string Mod, IReadOnlyList<MissionLinkRead> Sections)
{
    /// <summary>
    /// The identity of the section at an index, as the editor gives it to the section of the list file. The nickname is
    /// the key of the section when the section has one nickname line with one value. A nickname with a ',' or a ';' is
    /// not one value, and the link checks tell that the reader skips such a nickname.
    /// </summary>
    /// <param name="index">The index of the section in <see cref="Sections"/>.</param>
    public SectionIdentity IdentityOf(int index)
    {
        var key = KeyOf(Sections[index].Section);
        var ordinal = Sections.Take(index).Count(s => string.Equals(KeyOf(s.Section), key, StringComparison.OrdinalIgnoreCase));
        return new SectionIdentity(MissionListSection.Type, key, null, ordinal);
    }

    private static string? KeyOf(MissionListSection section) =>
        section.Lines.Where(l => l.Key.Equals(MissionLinkFields.Keys.Nickname, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToList() is [{ Value: { Length: > 0 } value }] && value.AsSpan().IndexOfAny(',', ';') < 0
            ? value
            : null;
}

/// <summary>
/// The links of the mission lists of the mods: the missions outside the story slots. Each mod with such missions has one
/// list, <c>DATA\MODS\&lt;mod folder&gt;\ol_missions.ini</c>. The engine reader reads the lists, with the rules of the
/// game and of OpenLancer Play. The lists also keep each section with its read (see <see cref="MissionLinkFields"/>), so
/// the link checks also see the sections that the reader skips.
/// </summary>
public sealed class MissionListLinks
{
    private static readonly Lazy<IReadOnlyList<StoryWindow>> StoryWindows =
        new(() => MissionWindow.All.Select(WindowOf).ToList());

    private readonly MissionList list;
    private readonly Dictionary<string, ListLink> byScript;

    // The data folder with the separator at the end, or null for no links.
    private readonly string? dataPath;

    private MissionListLinks(MissionList list, Dictionary<string, ListLink> byScript, IReadOnlyList<MissionListFile> lists,
        string? dataPath)
    {
        this.list = list;
        this.byScript = byScript;
        this.dataPath = dataPath;
        Lists = lists;
    }

    /// <summary>No links.</summary>
    public static MissionListLinks Empty { get; } = new(new MissionList(), [], [], null);

    /// <summary>The story windows in the order of the story.</summary>
    public static IReadOnlyList<StoryWindow> Windows => StoryWindows.Value;

    /// <summary>The good links of all lists, in the order of the mod folders and then in list order. A link can name the
    /// script of a story slot, and this list keeps it. The game never starts such a link as a new mission, so use
    /// <see cref="MissionScriptInfo.Link"/> for the link of a script.</summary>
    public IReadOnlyList<ListLink> All => list.Links;

    /// <summary>The lists in the order of the engine reader: the order of the mod folders. A list that the game cannot
    /// open is not in it, because the reader skips its mod.</summary>
    public IReadOnlyList<MissionListFile> Lists { get; }

    /// <summary>
    /// Reads the lists of a file system. A text placeholder of the mod (<c>$str:</c> or <c>$ifc:</c>) can take the place
    /// of a text id of an offer. The edit view keeps a placeholder that has no text yet, and W keeps each placeholder.
    /// So an offer text of a list of W can be a placeholder where the saved list gives a text id. The engine log gets
    /// each link and each skipped link with the reason, so do not call this method in a worker run of the mission checks.
    /// </summary>
    /// <param name="files">The files of the lists: the edit view, or the edit view with W of each changed list (see
    /// <see cref="EditSession"/>).</param>
    /// <param name="freelancerIni">The sections of <c>freelancer.ini</c>. They give the data folder.</param>
    public static MissionListLinks Read(FileSystem files, IReadOnlyList<Section> freelancerIni)
    {
        if (DataFolder(freelancerIni) is not { } dataPath)
            return Empty;
        var lists = ReadSections(files, dataPath);
        var list = MissionList.Read(files, dataPath, textPlaceholders: true);
        var byScript = new Dictionary<string, ListLink>(VfsPath.Comparer);
        foreach (var link in list.Links)
        {
            // When two links name one script, the first link in list order is the link of the script.
            if (VfsPath.Normalize(dataPath + link.Script) is { } path)
                byScript.TryAdd(path, link);
        }
        return new MissionListLinks(list, byScript, lists, dataPath);
    }

    /// <summary>
    /// Reads only the sections of the lists of a file system, without the engine reader, so the read writes nothing to
    /// the engine log. The commands of the links read W with it, also in an open batch.
    /// </summary>
    /// <param name="files">The files of the lists.</param>
    /// <param name="freelancerIni">The sections of <c>freelancer.ini</c>. They give the data folder.</param>
    /// <returns>The lists in the order of the engine reader (see <see cref="Lists"/>).</returns>
    internal static IReadOnlyList<MissionListFile> ReadLists(FileSystem files, IReadOnlyList<Section> freelancerIni) =>
        DataFolder(freelancerIni) is { } dataPath ? ReadSections(files, dataPath) : [];

    // The data folder as the engine reader needs it: with the separator at the end. A data folder at the install root
    // has no separator. Null when freelancer.ini has no data path.
    private static string? DataFolder(IReadOnlyList<Section> freelancerIni) =>
        DataPaths.Resolve(freelancerIni, "") is { } data ? data.Length == 0 ? "" : data + "\\" : null;

    /// <summary>The sections of each list, in the order of the engine reader. The reader looks for the script of a link
    /// below the DATA folder.</summary>
    private static List<MissionListFile> ReadSections(FileSystem files, string dataPath)
    {
        var mods = dataPath + "MODS";
        var folders = files.GetDirectories(mods);
        Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
        var result = new List<MissionListFile>();
        foreach (var folder in folders)
        {
            var path = $"{mods}\\{folder}\\{MissionList.FileName}";
            if (!files.FileExists(path))
                continue;
            byte[] bytes;
            try
            {
                bytes = files.ReadAllBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The engine reader skips the mod of such a list too, and its log tells the reason.
                continue;
            }
            var sections = MissionListSection.Parse(bytes)
                .Select(s => MissionLinkFields.Read(s, script => files.FileExists(dataPath + script)))
                .ToList();
            result.Add(new MissionListFile(VfsPath.Normalize(path) ?? path, folder, sections));
        }
        return result;
    }

    /// <summary>The link of a script, or null. When two links name the script, the first link in list order. This method
    /// also gives a link that names the script of a story slot. <see cref="MissionScriptInfo.Link"/> applies the rule
    /// that a slot script has no link.</summary>
    /// <param name="path">The install path of the script.</param>
    public ListLink? ForScript(string path) =>
        VfsPath.Normalize(path) is { } normal ? byScript.GetValueOrDefault(normal) : null;

    /// <summary>The link with this nickname, or null. Upper-case and lower-case letters are the same. This method also
    /// gives a link that names the script of a story slot.</summary>
    public ListLink? Find(string nickname) => list.Find(nickname);

    /// <summary>The install path in normal form of the script of a section, or null when the section has no script or
    /// its path is not a path of the game data. The engine reader looks for the script below the DATA folder.</summary>
    public string? ScriptOf(MissionLinkRead section) => InstallPath(section.Fields.Script);

    /// <summary>The install path in normal form of the script of a link, or null when its path is not a path of the game
    /// data.</summary>
    public string? ScriptOf(ListLink link) => InstallPath(link.Script);

    // The install path of a script path of a list: the reader looks for the script below the DATA folder.
    private string? InstallPath(string? script) =>
        dataPath != null && script != null ? VfsPath.Normalize(dataPath + script) : null;

    /// <summary>True when a section of a list names the script, also a section that the engine reader skips. So the
    /// script is a new mission that the mod means to link, also while its link has a problem.</summary>
    /// <param name="path">The install path of the script.</param>
    public bool Names(string path) =>
        VfsPath.Normalize(path) is { } normal &&
        Lists.Any(l => l.Sections.Any(s => VfsPath.Comparer.Equals(ScriptOf(s), normal)));

    /// <summary>
    /// The nickname of a script without a link: <c>&lt;mod id&gt;_&lt;file name&gt;</c>, with the file name of the
    /// script without its extension, in lower case. A script without a mod uses the file name alone. A ',' or a ';'
    /// becomes a '_', because the reader refuses them in a nickname. When a link of the lists has the nickname, a number
    /// goes at the end, for example <c>mymod_rescue_2</c>. So the new mission never shares the save state of a link.
    /// </summary>
    /// <param name="path">The path of the script.</param>
    /// <param name="modId">The mod of the script, or null.</param>
    public string DefaultNickname(string path, string? modId) => NewNickname(path, modId, n => Find(n) != null);

    /// <summary>The nickname of <see cref="DefaultNickname"/> with another test of a nickname in use. The first set of a
    /// link uses it with the nicknames of all sections of the lists, also of a section that the reader skips.</summary>
    /// <param name="path">The path of the script.</param>
    /// <param name="modId">The mod of the script, or null.</param>
    /// <param name="taken">True for a nickname that a link has. Upper-case and lower-case letters are the same.</param>
    internal static string NewNickname(string path, string? modId, Func<string, bool> taken)
    {
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        var dot = name.LastIndexOf('.');
        if (dot > 0)
            name = name[..dot];
        name = name.Trim().Replace(',', '_').Replace(';', '_').ToLowerInvariant();
        var stem = modId == null ? name : $"{modId}_{name}";
        var nickname = Fit(stem, "");
        for (var number = 2; taken(nickname); number++)
            nickname = Fit(stem, "_" + number.ToString(CultureInfo.InvariantCulture));
        return nickname;
    }

    // The longest start of the text that fits the limit of the reader together with the suffix. The limit counts UTF-8
    // bytes.
    private static string Fit(string text, string suffix)
    {
        var budget = MissionList.MaxNickname - Encoding.UTF8.GetByteCount(suffix);
        var (bytes, end) = (0, 0);
        foreach (var rune in text.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > budget)
                break;
            bytes += rune.Utf8SequenceLength;
            end += rune.Utf16SequenceLength;
        }
        return text[..end] + suffix;
    }

    // The story stages give the story missions before and after the stage of a window. The story slots give their
    // plain names.
    private static StoryWindow WindowOf(MissionWindow window)
    {
        var items = StoryStages.Default.Items;
        var before = SlotOf(items.Take(window.Stage + 1).LastOrDefault(i => i.Mission != null)?.Mission);
        var next = SlotOf(items.Skip(window.Stage + 1).FirstOrDefault(i => i.Mission != null)?.Mission);
        var stage = window.Stage.ToString(CultureInfo.InvariantCulture);
        var (label, title) = next == null || before == null
            ? ("After the story", $"After the story (stage {stage})")
            : ($"After {PlainName(before)}", $"Free time after {PlainName(before)} (stage {stage})");
        return new StoryWindow(window, label, next)
        {
            WorthGap = next != null && before?.Next is { Kind: NextMissionKind.Worth, Credits: var credits } ? credits : null,
            Title = title,
        };
    }

    private static StorySlot? SlotOf(string? controller) => controller == null
        ? null
        : MissionSchema.Retail.StorySlots.FirstOrDefault(s =>
            s.Controller.Equals(controller, StringComparison.OrdinalIgnoreCase));

    /// <summary>The plain name of a story mission: "Mission" and its number. The two slots of Mission 1 have one
    /// name.</summary>
    internal static string PlainName(StorySlot slot) =>
        $"Mission {int.Parse(string.Concat(slot.Slot.Where(char.IsAsciiDigit)), CultureInfo.InvariantCulture)}";
}
