using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor.Hierarchy;
using OpenLancer.Editor.Ui;
using OpenLancer.Editor.Ui.Fields;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Inspector page of a base: a <c>[Base]</c> of <c>universe.ini</c> (section F of the bases design). The completeness
/// panel comes first (UI rule 12). Then come the name, the system, the base file and the start room. The rooms, the
/// characters, the market lines and the objects that dock with the base follow. The closed section "Advanced" and the
/// mission lines that name the base are last. The panel adds the raw INI block of the <c>[Base]</c>. The page reads the
/// base view of W, so a new base shows before the save. A <c>[Base]</c> that is not the base of its nickname shows the
/// page of a section with a note (see <see cref="NoPageReason"/>).
/// </summary>
internal sealed class BasePage(EditorWindow window, PropertyGrid grid)
{
    private const string Key = "Section.Base";

    internal static readonly HelpText CompletenessHelp = new("Base completeness",
        "The seven parts that a base needs, from its entry in universe.ini to the object where the player docks. Each " +
        "missing step tells what is missing and why the game needs it.",
        "Nothing. The panel reads the base. Go to selects the item of a step.");

    internal static readonly HelpText BaseHelp = new("Base",
        "A place where the player docks. A base has its entry in universe.ini, its base file with the rooms and its " +
        "bar data. It also has its market and the objects that dock with it.",
        "The Name row writes the name text of the active mod. The Start room row writes the start_room line of the " +
        "base file.");

    internal static readonly HelpText RoomsHelp = new("Rooms",
        "The rooms of the base file. Each room has a room file with its scene, its doors and its dealers.",
        "Nothing on this page. Select a room to change its [Room] section.");

    internal static readonly HelpText CharactersHelp = new("Characters",
        "The bar characters and the dealers of the base, from its bar data in mBases.ini.",
        "Nothing on this page. Select a character to change its [GF_NPC] section.");

    internal static readonly HelpText MarketHelp = new("Market",
        "The goods that the dealers of the base buy and sell, one row for each good. The games keep the last line of a " +
        "good at a base.",
        "A marketgood line in a [BaseGood] of the base in a market file. A change of a line of a lower layer writes a " +
        "later line of the active mod.");

    internal static readonly HelpText DockHelp = new("Dock objects",
        "The objects of the systems whose dock_with or base line names the base. The player docks at an object with " +
        "the dock_with line.",
        "Nothing on this page. The button opens the system of the object and selects it.");

    /// <summary>The tooltip of the Kind row.</summary>
    internal const string KindTip = "The kind of the base from its start room. A station has the start room Deck. A " +
                                    "planet has the start room Cityscape or Planetscape. Other means another start " +
                                    "room, for example Bar. base_set_rooms adds rooms only from a base of the same kind.";

    private readonly MarketSection market = new(window, grid);
    private readonly SectionExtras extras = new(window, grid);
    private readonly MissionUsesRows missionRows = new(window, grid);
    private readonly SchemaPage sectionPage = new(window, grid);
    private Page? page;

    /// <summary>The models of the page of a base, with the edit view that they came from.</summary>
    /// <param name="Revision">The revision of the edit view (see <see cref="EditSession.Revision"/>).</param>
    /// <param name="Completeness">The seven steps of the base (see <see cref="BaseCompleteness"/>).</param>
    internal sealed record Page(EditSession Session, long Revision, BaseView View, CompletenessReport Completeness)
    {
        /// <summary>The models of a base in the edit view now, or null when no <c>[Base]</c> of W has the
        /// nickname.</summary>
        public static Page? Of(EditSession session, string nickname) =>
            session.Base(nickname) is { } view && BaseCompleteness.Of(session, view.Nickname) is { } report
                ? new Page(session, session.Revision, view, report)
                : null;
    }

    /// <summary>
    /// Why a <c>[Base]</c> has no base page, or null when it is the base of its nickname. The base page reads a base by
    /// its nickname, and the first <c>[Base]</c> with a nickname gives the base. So a <c>[Base]</c> without a nickname,
    /// or a later <c>[Base]</c> with the nickname of an earlier one, shows only its own keys. Then no row binds to the
    /// keys of another section.
    /// </summary>
    /// <param name="baseEntry">The <c>[Base]</c> that gives the base of the nickname (see <see cref="BaseView.Entry"/>),
    /// or null when no base has it.</param>
    internal static string? NoPageReason(SectionRef entry, SectionRef? baseEntry) =>
        entry.Id.Key is not { } nickname
            ? "This [Base] has no nickname, so it has no base page. The page shows only the keys of this section."
            : baseEntry != null && !baseEntry.Equals(entry)
                ? $"An earlier [Base] of universe.ini also has the nickname {nickname}. The base page shows that base, " +
                  "so this page shows only the keys of this section."
                : null;

    /// <summary>The label of the row of a dock object: what its lines do.</summary>
    internal static string DockLabel(BaseDockObject dock) =>
        dock.DocksWith && dock.HasBaseLine ? "Docks and links" : dock.DocksWith ? "Docks here" : "Links the base";

    /// <summary>The text of a room: its file, "shared" or "own", its doors and its dealers.</summary>
    internal static string RoomText(BaseRoomView room)
    {
        var parts = new List<string>();
        if (room.Own)
        {
            parts.Add("own room file");
        }
        else if (room.Shared)
        {
            parts.Add("shared room file");
        }

        var doors = room.Doors.Select(d => d.Target).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (doors.Count > 0)
        {
            parts.Add("doors to " + string.Join(", ", doors));
        }

        parts.AddRange(room.Dealers.Select(HierarchyModel.DealerText));
        return string.Join(", ", parts);
    }

    public void Draw(SectionRef entry)
    {
        if (window.Session is not { } session)
        {
            return;
        }

        var model = entry.Id.Key is { } nickname ? PageOf(nickname) : null;
        if (session.Edits.Get(entry) != null && NoPageReason(entry, model?.View.Entry) is { } reason)
        {
            if (grid.BeginSection(Key + ".NoPage", ObjectKinds.Base.Icon, "Base", true, BaseHelp))
            {
                grid.NoteRow($"{EditorIcons.InfoCircle}  {reason}");
                grid.EndSection();
            }

            sectionPage.Draw(entry);
            return;
        }

        if (model == null)
        {
            PanelStates.Message(SchemaPage.NoSection);
            return;
        }

        var view = model.View;
        Completeness(model);
        Identity(session, view);
        Rooms(session, view);
        Characters(session, view);
        market.DrawBase(view.Nickname, view.Market.Select(r => r.Line).ToList(), Key + ".Market", MarketHelp);
        DockObjects(session, view);
        Advanced(view);
        // A base lists the mission lines that name it (section 10.18 of the M6a design).
        missionRows.Section(view.Nickname, Key);
        // The rows above show each key of the schema of the [Base].
        extras.Draw([view.Entry], Key, moreKeys: false);
    }

    /// <summary>The page of the market of a base: a link to the base, then the market rows.</summary>
    public void DrawMarket(BaseMarket item)
    {
        if (window.Session is not { } session)
        {
            return;
        }

        if (PageOf(item.Base) is not { View: var view })
        {
            PanelStates.Message(SchemaPage.NoSection);
            return;
        }

        if (grid.BeginSection(Key + ".MarketOf", ObjectKinds.Base.Icon, "Base", true, BaseHelp))
        {
            grid.Reference("Of the base", ObjectKinds.Base, view.Nickname, session.SectionName(view.Entry), view.Entry);
            grid.EndSection();
        }

        market.DrawBase(view.Nickname, view.Market.Select(r => r.Line).ToList(), Key + ".Market", MarketHelp);
    }

    /// <summary>The sections of the raw INI block of the market of a base: the <c>[BaseGood]</c> sections of its
    /// lines.</summary>
    public IReadOnlyList<SectionRef> MarketSections(BaseMarket item) =>
        PageOf(item.Base)?.View.Market.Select(r => r.Line.Section).Distinct().ToList() ?? [];

    /// <summary>The completeness panel at the top of the page, with an info icon. A missing step has "Go to".</summary>
    private void Completeness(Page model)
    {
        ImGui.Spacing();
        ImGui.Indent();
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, EditorTheme.Label);
        ImGui.Text(model.Completeness.Title);
        ImGui.PopStyleColor();
        ImGui.SameLine();
        InfoIcon.Draw("##base-completeness-info", CompletenessHelp);
        CompletenessPanel.Draw("base-completeness", model.Completeness, false, GoTo);
        ImGui.Unindent();
        ImGui.Spacing();
    }

    /// <summary>The name, the system, the kind, the base file and the start room.</summary>
    private void Identity(EditorSession session, BaseView view)
    {
        if (!grid.BeginSection(Key + ".Base", ObjectKinds.Base.Icon, "Base", true, BaseHelp))
        {
            return;
        }

        using (grid.Bind(view.Entry))
        {
            // A base and the object that the game links to it have one name text (section C.5 of the bases design). So
            // the shared-name plan changes both.
            Help("Base", "strid_name");
            grid.Ids(Label("Base", "strid_name"), 0, "strid_name");
        }

        Help("Base", "system");
        var loaded = view.System == null ? null : session.GameData?.Items.Systems.Get(view.System);
        object? system = (object?)loaded ?? (view.System == null ? null : session.Edits.SystemSection(view.System));
        grid.Reference(Label("Base", "system"), ObjectKinds.StarSystem, view.System,
            view.System == null ? null : session.SystemName(view.System), system);
        grid.Help(KindTip);
        grid.Text("Kind", HierarchyModel.KindText(view.Kind));
        Help("Base", "file");
        grid.Reference(Label("Base", "file"), ObjectKinds.Base, view.File, null, view.Info);
        if (view.Info is { } info)
        {
            using (grid.Bind(info))
            {
                Help("BaseInfo", "start_room");
                grid.Text(Label("BaseInfo", "start_room"), view.StartRoom, "start_room");
            }
        }

        grid.EndSection();
    }

    /// <summary>One row for each room: its file, "shared" or "own", its doors and its dealers, and a button that selects
    /// its <c>[Room]</c>.</summary>
    private void Rooms(EditorSession session, BaseView view)
    {
        if (!grid.BeginSection(Key + ".Rooms", ObjectKinds.Room.Icon, "Rooms", true, RoomsHelp))
        {
            return;
        }

        if (view.Rooms.Count == 0)
        {
            grid.Row("Rooms", () => PropertyGrid.Field(null, hint: "The base file has no rooms"));
        }

        foreach (var room in view.Rooms)
        {
            grid.Help(room.File == null ? "The room names no room file." : $"Room file {room.File}.");
            grid.Reference(room.Nickname.Length > 0 ? room.Nickname : "Room", ObjectKinds.Room,
                room.File == null ? "No room file" : System.IO.Path.GetFileName(room.File), RoomText(room), room.Section);
        }

        grid.EndSection();
    }

    /// <summary>One row for each character: its role, its name and a button that selects its <c>[GF_NPC]</c>. The page
    /// of a character has the named rows of its look, its faction and its voice.</summary>
    private void Characters(EditorSession session, BaseView view)
    {
        if (!grid.BeginSection(Key + ".Characters", ObjectKinds.Character.Icon, "Characters", true, CharactersHelp))
        {
            return;
        }

        if (view.Characters.Count == 0)
        {
            grid.Row("Characters", () => PropertyGrid.Field(null, hint: "The base has no bar characters"));
        }

        foreach (var character in view.Characters)
        {
            var person = session.TextOf(character.Section, "individual_name").Split('\n', StringSplitOptions.TrimEntries)[^1];
            grid.Help(character.Room is { } room ? $"In the room {room}." : "The character has no room.");
            grid.Reference(HierarchyModel.RoleText(character.Role), ObjectKinds.Character, character.Nickname, person,
                character.Section);
        }

        BarData(session, view);
        grid.EndSection();
    }

    /// <summary>
    /// The rows of the bar data of the base under its characters: the <c>[MBase]</c>, and each child section that is no
    /// character. The fixed characters of a room are in its <c>[MRoom]</c>, and the crowd of a faction is in its
    /// <c>[BaseFaction]</c>. Each button selects the section, so its page shows.
    /// </summary>
    private void BarData(EditorSession session, BaseView view)
    {
        if (view.MBase is not { } mbase)
        {
            return;
        }

        grid.SubHeading("Bar data");
        grid.Help(BaseSectionPage.Help["MBase"].WhatItIs);
        grid.Reference("Bar data", ObjectKinds.Base, mbase.Id.Key, null, mbase);
        foreach (var part in view.MBaseParts.Where(p => !session.Edits.IsCharacterSection(p)))
        {
            var (label, value, name) = BarPart(session.Edits, part, session.SectionName);
            grid.Help(BaseSectionPage.Help.GetValueOrDefault(part.Id.Type)?.WhatItIs ?? part.Id.Type);
            grid.Reference(label, ObjectKinds.OfSection(part.Id.Type), value, name, part);
        }
    }

    /// <summary>
    /// The label of the row of a child section of the bar data, the text of its field and the name after the text. The
    /// text is the room of an <c>[MRoom]</c>, the faction of a <c>[BaseFaction]</c> with the name of the faction, or the
    /// mission offers of the job board of the <c>[MVendor]</c>, for example "2 to 4 mission offers".
    /// </summary>
    /// <param name="nameOf">Gives the name of a section, for example of a faction, or null for no names.</param>
    internal static (string Label, string Value, string? Name) BarPart(EditSession edits, SectionRef part,
        Func<SectionRef, string>? nameOf = null)
    {
        var view = edits.Get(part);
        List<string> Values(string key) => view?.Lines(key) is [{ Values.Count: > 0 } line, ..]
            ? line.Values.Select(v => v.ToString()!.Trim()).ToList()
            : [];
        string First(string key) => Values(key) is [var first, ..] ? first : "Not set";
        switch (part.Id.Type.ToLowerInvariant())
        {
            case "mroom":
                return ("Room characters", part.Id.Key ?? First("nickname"), null);
            case "basefaction":
                var faction = First("faction");
                var section = edits.Lists.List("faction")?.Find(faction)?.Section;
                var name = section != null && nameOf?.Invoke(section) is { Length: > 0 } text ? text : null;
                return ("Bar faction", faction, name);
            case "mvendor":
                return ("Job board", Values("num_offers") switch
                {
                    [] => "Not set",
                    [var least, var most, ..] when least != most => $"{least} to {most} mission offers",
                    [var count, ..] => $"{count} mission offers",
                }, null);
            default:
                return (part.Id.Type, part.Id.Key ?? part.Id.Type, null);
        }
    }

    /// <summary>One row for each object that names the base, with a button that opens its system and selects
    /// it.</summary>
    private void DockObjects(EditorSession session, BaseView view)
    {
        if (!grid.BeginSection(Key + ".Dock", ObjectKinds.Station.Icon, "Dock objects", true, DockHelp))
        {
            return;
        }

        if (view.DockObjects.Count == 0)
        {
            grid.Row("Dock objects", () => PropertyGrid.Field(null, hint: "No object docks with the base"));
        }

        foreach (var dock in view.DockObjects)
        {
            grid.Help(dock.DocksWith
                ? "The dock_with line of this object names the base, so the player docks at it."
                : "The base line of this object names the base. The game links the base to an object with this line " +
                  "and the same name.");
            grid.ReferenceTo(DockLabel(dock), ObjectKinds.Station, dock.Section.Id.Key ?? dock.Section.Id.ToString(),
                session.SectionName(dock.Section), () => window.GoTo(dock.Section));
        }

        grid.EndSection();
    }

    /// <summary>The closed section "Advanced": the keys of the <c>[Base]</c> that most bases do not need (UI rule
    /// 4).</summary>
    private void Advanced(BaseView view)
    {
        if (!grid.BeginSection(Key + ".Advanced", EditorIcons.Cog, "Advanced", false))
        {
            return;
        }

        using (grid.Bind(view.Entry))
        {
            foreach (var row in BaseKeyRows.Of("Base").Where(r => r.Advanced))
            {
                grid.Help(row.Help);
                grid.Text(row.Label, null, row.Key);
            }
        }

        grid.EndSection();
    }

    private void Help(string type, string key) => grid.Help(BaseKeyRows.Of(type, key)!.Help);

    private static string Label(string type, string key) => BaseKeyRows.Of(type, key)!.Label;

    private void GoTo(object target)
    {
        if (target is SectionRef section)
        {
            window.GoTo(section);
        }
    }

    /// <summary>The models of a base, made again after each change of the edit view.</summary>
    private Page? PageOf(string nickname)
    {
        if (window.Session is not { } session)
        {
            return null;
        }

        var edits = session.Edits;
        if (page is not { } known || !ReferenceEquals(known.Session, edits) || known.Revision != edits.Revision ||
            !string.Equals(known.View.Nickname, nickname, StringComparison.OrdinalIgnoreCase))
        {
            page = Page.Of(edits, nickname);
        }

        return page;
    }
}
