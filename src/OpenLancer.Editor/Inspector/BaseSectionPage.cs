using System;
using System.Collections.Generic;
using System.Linq;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Editor.Ui;
using OpenLancer.Editor.Ui.Fields;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Inspector page of a part of a base (section F of the bases design). A part is a <c>[BaseInfo]</c> or a
/// <c>[Room]</c> of a base file, or an <c>[MBase]</c> of <c>mBases.ini</c> and its children. Each key has the plain label and
/// the tooltip of <see cref="BaseKeyRows"/>, and a key that names data has the picker of its list. The fixtures of an
/// <c>[MRoom]</c> and the crowd of a <c>[BaseFaction]</c> are list widgets. The keys that most bases do not need are in
/// the closed section "Advanced". A part that the active mod cannot change shows the reason at the top. The panel adds the
/// raw INI block.
/// </summary>
internal sealed class BaseSectionPage(EditorWindow window, PropertyGrid grid)
{
    /// <summary>The help of the info icon of each part, by section type.</summary>
    internal static readonly IReadOnlyDictionary<string, HelpText> Help =
        new Dictionary<string, HelpText>(StringComparer.OrdinalIgnoreCase)
        {
            ["BaseInfo"] = new("Base file",
                "The base file names the base and the room where the player lands. Its [Room] sections list the rooms.",
                "The [BaseInfo] section of the base file."),
            ["Room"] = new("Room", "A room of the base: its nickname and the room file with its scene, doors and dealers.",
                "A [Room] section of the base file."),
            ["MBase"] = new("Bar data",
                "The bar data of a base: the faction that runs it, the mission difficulty, the characters and the crowd.",
                "The [MBase] section of mBases.ini. Its child sections follow it."),
            ["MVendor"] = new("Job board", "The number of mission offers on the job board of the base.",
                "An [MVendor] section after the [MBase] of the base in mBases.ini."),
            ["BaseFaction"] = new("Bar faction",
                "A faction whose characters show in the bar of the base, with its weight and its crowd characters.",
                "A [BaseFaction] section after the [MBase] of the base in mBases.ini."),
            ["GF_NPC"] = new("Character",
                "A character of the bar data: its name, its look, its faction and its voice.",
                "A [GF_NPC] section after the [MBase] of the base in mBases.ini."),
            ["MRoom"] = new("Room characters",
                "The characters of one room of the base: the size of the crowd and the characters at fixed places.",
                "An [MRoom] section after the [MBase] of the base in mBases.ini."),
        };

    /// <summary>The data list of the cutscene files: the idle script of a fixture names one of them.</summary>
    private const string CutsceneList = "cutscene";

    /// <summary>The columns of the list widget of the fixtures of an <c>[MRoom]</c>.</summary>
    internal static readonly ListFieldSpec FixtureSpec = new(BaseKeyRows.FixtureKey, "Fixed characters",
        BaseKeyRows.Of("MRoom", BaseKeyRows.FixtureKey)!.Help, ListFieldCodec.RepeatedKey, [BaseKeyRows.FixtureKey],
        [
            new ListColumn("Character", 0, ListColumnKind.Reference, BaseView.CharacterList,
                Help: "The character at this place. It must be a character of this bar data."),
            new ListColumn("Place", 1, ListColumnKind.Text,
                Help: "The point of the room scene where the character stands."),
            new ListColumn("Idle script", 2, ListColumnKind.Reference, CutsceneList,
                Help: "The cutscene script that the character plays while it waits. It must be a cutscene file of the " +
                      "game data."),
            new ListColumn("Role", 3, ListColumnKind.Token, Tokens: BaseKeyRows.Roles,
                TokenLabels: BaseKeyRows.Roles.Select(r => Hierarchy.HierarchyModel.RoleText(r)!).ToList(),
                Help: "What the character does: the bartender, the commodity trader, the equipment dealer or the ship " +
                      "dealer."),
        ])
    {
        Items = "fixed characters",
        AddLabel = "Add fixed character",
    };

    /// <summary>The column of the list widget of the crowd of a <c>[BaseFaction]</c>.</summary>
    internal static readonly ListFieldSpec NpcSpec = new(BaseKeyRows.NpcKey, "Crowd characters",
        BaseKeyRows.Of("BaseFaction", BaseKeyRows.NpcKey)!.Help, ListFieldCodec.RepeatedKey, [BaseKeyRows.NpcKey],
        [
            new ListColumn("Character", 0, ListColumnKind.Reference, BaseView.CharacterList,
                Help: "A character of this bar data that can show in the bar for this faction."),
        ])
    {
        Items = "crowd characters",
        AddLabel = "Add crowd character",
    };

    private readonly SectionExtras extras = new(window, grid);
    private readonly Dictionary<string, ListField> lists = [];

    /// <summary>True for a section that this page shows: a section of a base file or of <c>mBases.ini</c> that the
    /// table of the keys knows.</summary>
    internal static bool Shows(EditSession edits, SectionRef section) =>
        BaseKeyRows.Knows(section.Id.Type) && (edits.IsBaseFile(section.Path) || edits.IsMBasesFile(section.Path));

    /// <summary>
    /// Why the active mod cannot change a part of a base, in plain words, or null when it can. It is the text of the
    /// chip of the page (see <see cref="FieldBinding.SectionLockText"/>). A patch finds a section of <c>mBases.ini</c>
    /// by its nickname. So an <c>[MVendor]</c> or a <c>[BaseFaction]</c> of a lower layer, which have no nickname, and
    /// an <c>[MRoom]</c> whose nickname another <c>[MRoom]</c> has, take no edit. The note of such a lock of the patch
    /// layer says so. The sections of a base that the active mod adds take edits. A session that takes no edits gives
    /// no note: the chip of the page tells it.
    /// </summary>
    internal static string? ReadOnlyNote(EditSession edits, SectionRef section)
    {
        if (edits.ReadOnlyReason != null || edits.Get(section) is not { } view ||
            FieldBinding.SectionLockText(edits, section, view) is not { } reason)
        {
            return null;
        }

        return view.PatchLock != null && edits.IsMBasesFile(section.Path)
            ? reason + " A patch finds a section of mBases.ini by its nickname."
            : reason;
    }

    public void Draw(SectionRef section)
    {
        if (window.Session is not { } session)
        {
            return;
        }

        if (session.Edits.Get(section) is not { } view)
        {
            PanelStates.Message(SchemaPage.NoSection);
            return;
        }

        var type = view.Type;
        var key = $"Section.{type}";
        var rows = BaseKeyRows.Of(type);
        var help = Help.GetValueOrDefault(type);
        if (grid.BeginSection(key + ".Rows", ObjectKinds.OfSection(type).Icon, help?.Title ?? type, true, help))
        {
            if (ReadOnlyNote(session.Edits, section) is { } note)
            {
                grid.NoteRow($"{EditorIcons.Lock}  {note}");
            }

            BaseLink(session, section);
            Rows(session, section, rows.Where(r => !r.Advanced));
            grid.EndSection();
        }

        var advanced = rows.Where(r => r.Advanced).ToList();
        if (advanced.Count > 0 && grid.BeginSection(key + ".Advanced", EditorIcons.Cog, "Advanced", false))
        {
            Rows(session, section, advanced);
            grid.EndSection();
        }

        // The table has a row for each key of the schema, so only the keys that the engine does not read remain.
        extras.Draw([section], key, moreKeys: false);
    }

    /// <summary>The row that selects the base of the part, so the base page shows (UI rule 6).</summary>
    private void BaseLink(EditorSession session, SectionRef section)
    {
        if (BaseCommands.BaseOf(session.Edits, section) is not { } nickname || session.Edits.Base(nickname) is not { } view)
        {
            return;
        }

        grid.Help("The base of this part. The button shows the base page.");
        grid.Reference("Of the base", ObjectKinds.Base, view.Nickname, session.SectionName(view.Entry), view.Entry);
    }

    /// <summary>The rows of the keys of a part. The fixtures and the crowd get a list widget. A key with named values,
    /// for example the mission offers of a job board, gets a whole-number field for each value. Each other key gets a
    /// bound row with its plain label and its tooltip.</summary>
    private void Rows(EditorSession session, SectionRef section, IEnumerable<BaseKeyRows.Row> rows)
    {
        using (grid.Bind(section))
        {
            foreach (var row in rows)
            {
                if (ListSpec(row) is { } spec)
                {
                    List(session, section, spec);
                    continue;
                }

                grid.Help(row.Help);
                if (row.Values is { } values)
                {
                    // Without a line, the engine uses 0 for each value.
                    grid.WholeNumbers(row.Label, values.Names.Select(_ => 0.0).ToList(), ValueLabels(values), values.Min,
                        values.Max, row.Key);
                    continue;
                }

                grid.Text(row.Label, null, row.Key);
            }
        }
    }

    /// <summary>The labels of the fields of named values, in the order of the line.</summary>
    internal static PropertyGrid.ComponentLabel[] ValueLabels(BaseKeyRows.WholeValues values) =>
        values.Names.Select(n => new PropertyGrid.ComponentLabel(n, EditorTheme.Label)).ToArray();

    /// <summary>The spec of the list widget of a row, or null for a row with one field.</summary>
    private static ListFieldSpec? ListSpec(BaseKeyRows.Row row) =>
        row.Type.Equals("MRoom", StringComparison.OrdinalIgnoreCase) && row.Key == BaseKeyRows.FixtureKey ? FixtureSpec
        : row.Type.Equals("BaseFaction", StringComparison.OrdinalIgnoreCase) && row.Key == BaseKeyRows.NpcKey ? NpcSpec
        : null;

    /// <summary>
    /// A list widget of the lines of one key (UI rule 3): one row for each line, with Add, Remove and reorder. The
    /// character column picks a character of the bar data of the base, and the idle script column picks a cutscene file.
    /// Each name outside its list is an error. One gesture writes all lines of the key in one Undo step.
    /// </summary>
    private void List(EditorSession session, SectionRef section, ListFieldSpec spec)
    {
        var edits = session.Edits;
        if (edits.Get(section) is not { } view)
        {
            return;
        }

        var binding = FieldBinding.Create(edits, section, view, spec.Keys[0]);
        var model = ListFieldModel.Read(spec, view.Lines(spec.Keys[0]).Select(l => new ListFieldLine(l.Name, l.Values)).ToList());
        var reason = binding.ReadOnlyReason ?? session.NoEditReason ??
                     (window.IsEditing ? "Wait until the field edit ends." : null);
        var characters = binding.Parts?.List;
        var problems = reason == null
            ? model.Check((list, value) => ListOf(edits, characters, list)?.Find(value) != null,
                list => ListOf(edits, characters, list)?.Label ?? list)
            : null;
        if (!lists.TryGetValue(spec.Id, out var widget))
        {
            lists[spec.Id] = widget = new ListField();
        }

        // The widget asks the entries of a column for each cell, so it reads each list one time in a frame.
        var entries = new Dictionary<string, IReadOnlyList<(ListEntry Entry, string Name)>>(StringComparer.Ordinal);
        grid.FullRow(() =>
        {
            var changed = widget.Draw($"{section}/{spec.Id}", model, new HelpText(spec.Label, spec.Help ?? "",
                    $"One {spec.Keys[0]} line for each entry in the section."), reason, problems,
                entries: list => entries.TryGetValue(list, out var known)
                    ? known
                    : entries[list] = Entries(session, ListOf(edits, characters, list)),
                changed: binding.Origin == ValueOrigin.ActiveMod);
            if (changed != null)
            {
                var lines = changed.Write().Select(l => string.Join(", ", l.Texts)).ToList();
                window.Commands.Run(e => FieldCommands.SetLines(e, section, spec.Keys[0], lines));
            }
        });
    }

    /// <summary>The list of a column: the characters of the bar data of the base, or a data list of the edit view, for
    /// example the cutscene files.</summary>
    /// <param name="characters">The characters of the bar data of the base, or null.</param>
    internal static ListView? ListOf(EditSession edits, ListView? characters, string list) =>
        list == BaseView.CharacterList ? characters : edits.Lists.List(list);

    /// <summary>The entries of a list with their names in the picker.</summary>
    private static IReadOnlyList<(ListEntry Entry, string Name)> Entries(EditorSession session, ListView? list) =>
        list?.Entries.Select(e => (e, Name(session, e))).ToList() ?? [];

    /// <summary>The name of an entry in the picker. A character has the person of its name text, and a file has its name
    /// without the extension. Else the entry has its value.</summary>
    private static string Name(EditorSession session, ListEntry entry) =>
        entry.Section != null &&
        session.TextOf(entry.Section, "individual_name").Split('\n', StringSplitOptions.TrimEntries)[^1] is
            { Length: > 0 } person
            ? person
            : entry.Name ?? entry.Value;
}
